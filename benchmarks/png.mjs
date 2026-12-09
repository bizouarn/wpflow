// Lossless PNG optimizer without dependencies, so that the committed images are already as small as the bots would make them:
// Chrome writes its screenshots quickly, not compactly.
//
//   node benchmarks/png.mjs <file.png>...     optimizes in place, only when the result is smaller
//
// The pixels are kept exactly. An opaque image drops its alpha channel, an image of 256 colors or fewer becomes a palette
// (with the smallest bit depth), every row filter strategy is tried with zlib at its best level, and the smallest file wins.
// Metadata chunks (text, time, physical size, color profile) are dropped. Other images (16-bit, interlaced, gray) are left as is.
import { readFileSync, writeFileSync } from 'node:fs';
import { inflateSync, deflateSync, constants } from 'node:zlib';
import { fileURLToPath } from 'node:url';
import { resolve } from 'node:path';

const signature = Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]);
const crcTable = Array.from({ length: 256 }, (_, n) => {
    let c = n;
    for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1;
    return c >>> 0;
});
const crc = bytes => {
    let c = 0xffffffff;
    for (const b of bytes) c = crcTable[(c ^ b) & 0xff] ^ (c >>> 8);
    return (c ^ 0xffffffff) >>> 0;
};

function chunk(type, data) {
    const out = Buffer.alloc(12 + data.length);
    out.writeUInt32BE(data.length, 0);
    out.write(type, 4, 'ascii');
    data.copy(out, 8);
    out.writeUInt32BE(crc(out.subarray(4, 8 + data.length)), 8 + data.length);
    return out;
}

/** The RGBA pixels of a non-interlaced 8-bit RGB or RGBA PNG, or null for another kind. */
function decode(file) {
    if (!file.subarray(0, 8).equals(signature)) return null;
    let header = null;
    const data = [];
    for (let at = 8; at < file.length;) {
        const length = file.readUInt32BE(at), type = file.toString('ascii', at + 4, at + 8);
        const body = file.subarray(at + 8, at + 8 + length);
        if (type === 'IHDR') header = { width: body.readUInt32BE(0), height: body.readUInt32BE(4), depth: body[8], color: body[9], interlace: body[12] };
        else if (type === 'IDAT') data.push(body);
        else if (type === 'IEND') break;
        at += 12 + length;
    }
    if (!header || header.depth !== 8 || header.interlace !== 0 || (header.color !== 2 && header.color !== 6)) return null;
    const { width, height } = header, channels = header.color === 6 ? 4 : 3, stride = width * channels;
    const raw = inflateSync(Buffer.concat(data));
    const rows = Buffer.alloc(stride * height);
    for (let y = 0; y < height; y++) {
        const filter = raw[y * (stride + 1)], line = raw.subarray(y * (stride + 1) + 1, (y + 1) * (stride + 1));
        const row = rows.subarray(y * stride, (y + 1) * stride), up = y > 0 ? rows.subarray((y - 1) * stride, y * stride) : null;
        for (let i = 0; i < stride; i++) {
            const a = i >= channels ? row[i - channels] : 0, b = up ? up[i] : 0, c = up && i >= channels ? up[i - channels] : 0;
            row[i] = (line[i] + [0, a, b, (a + b) >> 1, paeth(a, b, c)][filter]) & 0xff;
        }
    }
    const rgba = Buffer.alloc(width * height * 4);
    for (let p = 0; p < width * height; p++) {
        rgba[p * 4] = rows[p * channels];
        rgba[p * 4 + 1] = rows[p * channels + 1];
        rgba[p * 4 + 2] = rows[p * channels + 2];
        rgba[p * 4 + 3] = channels === 4 ? rows[p * channels + 3] : 255;
    }
    return { width, height, rgba };
}

function paeth(a, b, c) {
    const p = a + b - c, pa = Math.abs(p - a), pb = Math.abs(p - b), pc = Math.abs(p - c);
    return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
}

/** The smallest layout that holds the pixels exactly: palette, RGB or RGBA, as unfiltered rows. */
function layout({ width, height, rgba }) {
    const count = width * height;
    let opaque = true;
    const colors = new Map();
    for (let p = 0; p < count; p++) {
        if (rgba[p * 4 + 3] !== 255) opaque = false;
        if (colors.size <= 256) {
            const key = rgba.readUInt32BE(p * 4);
            if (!colors.has(key)) colors.set(key, colors.size);
        }
    }

    if (colors.size <= 256) {
        // Translucent entries first, so that tRNS can stop after the last of them.
        const entries = [...colors.keys()].sort((x, y) => ((x & 0xff) === 255) - ((y & 0xff) === 255));
        const index = new Map(entries.map((key, i) => [key, i]));
        const depth = entries.length <= 2 ? 1 : entries.length <= 4 ? 2 : entries.length <= 16 ? 4 : 8;
        const stride = Math.ceil(width * depth / 8), rows = Buffer.alloc(stride * height);
        for (let y = 0; y < height; y++)
            for (let x = 0; x < width; x++) {
                const i = index.get(rgba.readUInt32BE((y * width + x) * 4)), bit = x * depth;
                rows[y * stride + (bit >> 3)] |= i << (8 - depth - (bit & 7));
            }
        const plte = Buffer.alloc(entries.length * 3);
        entries.forEach((key, i) => { plte[i * 3] = key >>> 24; plte[i * 3 + 1] = (key >>> 16) & 0xff; plte[i * 3 + 2] = (key >>> 8) & 0xff; });
        const translucent = entries.filter(key => (key & 0xff) !== 255).length;
        const extra = [chunk('PLTE', plte)];
        if (translucent > 0) extra.push(chunk('tRNS', Buffer.from(entries.slice(0, translucent).map(key => key & 0xff))));
        return { color: 3, depth, bpp: 1, stride, rows, extra };
    }

    const channels = opaque ? 3 : 4, stride = width * channels, rows = Buffer.alloc(stride * height);
    for (let p = 0; p < count; p++) for (let k = 0; k < channels; k++) rows[p * channels + k] = rgba[p * 4 + k];
    return { color: opaque ? 2 : 6, depth: 8, bpp: channels, stride, rows, extra: [] };
}

/** The rows with a filter byte each: one filter for all (0 to 4), or the one of smallest sum per row (-1). */
function filtered({ bpp, stride, rows }, height, strategy) {
    const out = Buffer.alloc((stride + 1) * height), trial = Buffer.alloc(stride);
    for (let y = 0; y < height; y++) {
        const row = rows.subarray(y * stride, (y + 1) * stride), up = y > 0 ? rows.subarray((y - 1) * stride, y * stride) : null;
        const target = out.subarray(y * (stride + 1) + 1, (y + 1) * (stride + 1));
        let best = Infinity;
        for (const filter of strategy >= 0 ? [strategy] : [0, 1, 2, 3, 4]) {
            let sum = 0;
            for (let i = 0; i < stride; i++) {
                const a = i >= bpp ? row[i - bpp] : 0, b = up ? up[i] : 0, c = up && i >= bpp ? up[i - bpp] : 0;
                const v = (row[i] - [0, a, b, (a + b) >> 1, paeth(a, b, c)][filter]) & 0xff;
                trial[i] = v;
                sum += v < 128 ? v : 256 - v;
            }
            if (sum < best) {
                best = sum;
                out[y * (stride + 1)] = filter;
                trial.copy(target);
            }
        }
    }
    return out;
}

/** The smallest encoding of a PNG file, or null if it is not smaller (or not a kind this handles). */
export function optimize(file) {
    const image = decode(file);
    if (!image) return null;
    const shape = layout(image);
    const header = Buffer.alloc(13);
    header.writeUInt32BE(image.width, 0);
    header.writeUInt32BE(image.height, 4);
    header[8] = shape.depth;
    header[9] = shape.color;
    let best = null;
    for (const strategy of [-1, 0, 1, 2, 3, 4]) {
        const data = filtered(shape, image.height, strategy);
        for (const zlibStrategy of [constants.Z_DEFAULT_STRATEGY, constants.Z_FILTERED]) {
            const idat = deflateSync(data, { level: 9, memLevel: 9, strategy: zlibStrategy });
            if (!best || idat.length < best.length) best = idat;
        }
    }
    const result = Buffer.concat([signature, chunk('IHDR', header), ...shape.extra, chunk('IDAT', best), chunk('IEND', Buffer.alloc(0))]);
    return result.length < file.length ? result : null;
}

/** Optimizes a PNG file in place; returns its size before and after. */
export function optimizeFile(path) {
    const file = readFileSync(path);
    const result = optimize(file);
    if (result) writeFileSync(path, result);
    return { before: file.length, after: (result ?? file).length };
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
    for (const path of process.argv.slice(2)) {
        const { before, after } = optimizeFile(path);
        console.log(`${path} ${(before / 1024).toFixed(1)} KB -> ${(after / 1024).toFixed(1)} KB`);
    }
}
