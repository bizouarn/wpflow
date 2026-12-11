// Draws the charts from the result tables of benchmarks/README.md and renders them with an installed Chrome:
//   assets/benchmark.png          the overview at 2000 nodes, shown by the project README
//   benchmarks/images/wpf.png            every WPF time at 100, 500 and 2000 nodes
//   benchmarks/images/wpf-memory.png     every WPF memory diagnostic
//   benchmarks/images/wpf-minimap.png    WPF with each library's minimap shown
//   benchmarks/images/blazor.png         the times for Blazor WebAssembly
//   benchmarks/images/blazor-memory.png  its memory diagnostics
//
//   node benchmarks/chart.mjs
//
// After a new measure, update the tables of the README and run this again: no value is written here.
import { readFileSync, writeFileSync, mkdirSync, mkdtempSync, existsSync, statSync, copyFileSync, rmSync } from 'node:fs';
import { execFileSync } from 'node:child_process';
import { tmpdir } from 'node:os';
import { join, resolve, dirname } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { optimizeFile } from './png.mjs';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const readme = readFileSync(join(root, 'benchmarks', 'README.md'), 'utf8').replace(/\r/g, '');
const ink = '#EAF2F8', muted = '#9DB2C4', surface = '#0B1A2B', card = '#10233A';
const sizes = [100, 500, 2000];

// A color follows its library in every chart (checked for color vision deficiencies on the card color).
const series = {
    'wpflow': { color: '#22A877', name: 'wpflow' },
    'wpflow-mvvm': { color: '#C98500', name: 'wpflow MVVM' },
    'wpflow-virt': { color: '#D55181', name: 'wpflow virtualized' },
    'nodify': { color: '#4B8FE0', name: 'Nodify 7.3.0', short: 'Nodify' },
    'wpflow-minimap': { color: '#22A877', name: 'wpflow + MiniMap', short: 'wpflow' },
    'nodify-minimap': { color: '#4B8FE0', name: 'Nodify 7.3.0 + Minimap', short: 'Nodify' },
    'zbd': { color: '#4B8FE0', name: 'Z.Blazor.Diagrams 3.0.5', short: 'Z.Blazor' },
};
const label = key => series[key].short ?? series[key].name.replace('virtualized', 'virt.');

/** The table of a "### title" section: { measure: { nodes: { library: value } } }. A value followed by "\*" covers a partial graph. */
function table(title) {
    const heading = `\n### ${title}\n`;
    const start = readme.indexOf(heading);
    if (start < 0) throw new Error(`no section "${title}" in the README`);
    const lines = readme.slice(start + heading.length).split(/\n##/)[0].split('\n').filter(line => line.startsWith('|'));
    const cells = line => line.split('|').slice(1, -1).map(c => c.trim());
    const libraries = cells(lines[0]).slice(2);
    const measures = {};
    for (const line of lines.slice(2)) {
        const [measure, nodes, ...values] = cells(line);
        const entry = (measures[measure] ??= {})[Number(nodes)] = { partial: new Set() };
        libraries.forEach((library, i) => {
            entry[library] = Number(values[i].replace('\\*', ''));
            if (values[i].endsWith('\\*')) entry.partial.add(library);
        });
    }
    return measures;
}

const wpf = table('WPF'), blazor = table('Blazor WebAssembly');
const wpfMinimap = table('WPF with the minimap');
const wpfMemory = table('WPF memory'), blazorMemory = table('Blazor WebAssembly memory');
const download = readme.match(/about (\d+) KB for wpflow, (\d+) KB for Z\.Blazor\.Diagrams/);
const value = (measures, measure, nodes, library) => {
    const v = measures[measure]?.[nodes]?.[library];
    if (!Number.isFinite(v)) throw new Error(`no value for ${measure}, ${nodes} nodes, ${library}`);
    return v;
};
const barOf = (measures, measure, nodes, library, scale = 1) =>
    [library, value(measures, measure, nodes, library) * scale, measures[measure][nodes].partial.has(library)];

function format(v, unit, partial) {
    const shown = v < 1 ? v.toFixed(2) : v < 10 ? v.toFixed(1) : Math.round(v);
    return `${shown} ${unit}${partial ? ' *' : ''}`;
}

function canvas(width) {
    const out = [];
    const text = (x, y, content, { size = 13, fill = ink, weight = 400, heading = false } = {}) =>
        out.push(`<text x="${x}" y="${y}" font-size="${size}" fill="${fill}" font-weight="${weight}"` +
            ` font-family="${heading ? 'Bahnschrift, ' : ''}'Segoe UI', sans-serif">${content}</text>`);
    const rect = (x, y, w, h, fill, radius) => out.push(`<rect x="${x}" y="${y}" width="${w}" height="${h}" rx="${radius}" fill="${fill}"/>`);
    // A bar square at its baseline and rounded at its data end.
    const bar = (x, y, w, h, fill) => {
        const r = Math.min(4, w);
        out.push(`<path d="M${x},${y}h${w - r}q${r},0 ${r},${r}v${h - 2 * r}q0,${r} ${-r},${r}h${r - w}z" fill="${fill}"/>`);
    };
    const legend = (x, y, libraries) => {
        for (const key of libraries) {
            rect(x, y - 10, 10, 10, series[key].color, 2);
            text(x + 16, y, series[key].name, { fill: muted });
            x += 34 + series[key].name.length * 7;
        }
    };
    const render = (height, file) => {
        const svg = `<svg xmlns="http://www.w3.org/2000/svg" width="${width}" height="${height}" viewBox="0 0 ${width} ${height}">` +
            `<rect width="100%" height="100%" fill="${surface}"/>\n${out.join('\n')}\n</svg>\n`;
        const work = mkdtempSync(join(tmpdir(), 'wpflow-chart-'));
        const source = join(work, 'chart.svg'), shot = join(work, 'chart.png');
        writeFileSync(source, svg);
        const chrome = process.env.CHROME ?? ['C:/Program Files/Google/Chrome/Application/chrome.exe',
            'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'].find(existsSync);
        if (!chrome) throw new Error('no Chrome or Edge found: set CHROME to the path of a Chromium browser');
        // Its own profile: otherwise the browser may hand the page to one already running and return before the image is written.
        execFileSync(chrome, ['--headless', '--disable-gpu', '--hide-scrollbars', '--force-device-scale-factor=2',
            `--user-data-dir=${join(work, 'profile')}`, `--window-size=${width},${height}`, `--screenshot=${shot}`,
            pathToFileURL(source).href]);
        waitForFile(shot);
        mkdirSync(dirname(join(root, file)), { recursive: true });
        copyFileSync(shot, join(root, file));
        rmSync(work, { recursive: true, force: true, maxRetries: 5 });
        // Compressed here, losslessly, so that the committed image needs no optimizing bot.
        const { before, after } = optimizeFile(join(root, file));
        console.log(`${file} ${width * 2}x${height * 2}, ${Math.round(before / 1024)} KB -> ${Math.round(after / 1024)} KB`);
    };
    return { text, rect, bar, legend, render };
}

/** Waits until the browser has written the whole image: it exists and its size no longer changes. */
function waitForFile(path, timeoutMs = 30000) {
    const sleep = ms => Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, ms);
    let size = -1;
    for (const end = Date.now() + timeoutMs; Date.now() < end; sleep(200)) {
        const now = existsSync(path) ? statSync(path).size : -1;
        if (now > 0 && now === size) return;
        size = now;
    }
    throw new Error(`the browser wrote no image at ${path}`);
}

const notes = [
    'BenchmarkDotNet means on a laptop, i7-8550U, 8 GB RAM, GeForce 930MX, mains power, High performance plan, default settings. WPF: UI thread time.',
    'Blazor: headless Edge, no AOT. Per input: scripted event to updated DOM, without painting. CPU: real mouse input.',
];
const partialNote = '* Virtualized graph: only its visible part is created, so this memory is not comparable.';
const margin = 24, gap = 16, row = 22;

/** One panel: groups of bars on a common scale. */
function panel(c, x, y, width, height, title, unit, groups) {
    const labelWidth = 94, valueWidth = 74;
    c.rect(x, y, width, height, card, 8);
    c.text(x + 14, y + 25, title, { size: 14, weight: 600 });
    const max = Math.max(...groups.flatMap(g => g.rows.map(r => r[1])));
    const track = width - 28 - labelWidth - valueWidth;
    let at = y + 40;
    for (const group of groups) {
        if (group.title) {
            c.text(x + 14, at + 12, group.title, { size: 12, weight: 600 });
            at += 20;
        }
        for (const [library, v, partial] of group.rows) {
            c.text(x + 14, at + 13, label(library), { size: 12, fill: muted });
            const w = Math.max(2, v / max * track);
            c.bar(x + 14 + labelWidth, at + 2, w, 14, series[library].color);
            c.text(x + 14 + labelWidth + w + 6, at + 13, format(v, unit, partial), { size: 12, weight: 600 });
            at += row;
        }
    }
}

// ---------- Overview at 2000 nodes ----------

function overview() {
    const width = 960, panelWidth = (width - 2 * margin - 2 * gap) / 3, panelHeight = 40 + 4 * row + 10;
    const c = canvas(width);
    const rows = (measures, measure, libraries, scale = 1) =>
        [{ rows: libraries.map(l => barOf(measures, measure, 2000, l, scale)) }];
    const three = ['wpflow', 'wpflow-virt', 'nodify'], four = ['wpflow', 'wpflow-mvvm', 'wpflow-virt', 'nodify'];
    const web = ['wpflow', 'wpflow-virt', 'zbd'];
    const sections = [
        {
            title: 'WPF', legend: four,
            panels: [
                ['First display', 's', rows(wpf, 'First display (ms)', three, 0.001)],
                ['Pan, per frame', 'ms', rows(wpf, 'Pan (ms)', three)],
                ['Zoom, per frame', 'ms', rows(wpf, 'Zoom (ms)', three)],
                ['Move 1 node, per frame', 'ms', rows(wpf, 'Move 1 node (ms)', four)],
                ['Move 50 nodes, per frame', 'ms', rows(wpf, 'Move 50 nodes (ms)', four)],
                ['Managed memory', 'MB', rows(wpfMemory, 'Managed memory (MB)', three)],
                ['Allocated, first display', 'MB', rows(wpfMemory, 'First display, allocated (MB)', three)],
                ['Allocated, move 1 node', 'KB', rows(wpfMemory, 'Move 1 node, allocated (KB)', four)],
            ],
        },
        {
            title: 'Blazor WebAssembly', legend: web,
            panels: [
                ['First display', 's', rows(blazor, 'First display (ms)', web, 0.001)],
                ['Pan, per input', 'ms', rows(blazor, 'Pan, per input (ms)', web)],
                ['Zoom, per input', 'ms', rows(blazor, 'Zoom, per input (ms)', web)],
                ['Node drag, per move', 'ms', rows(blazor, 'Drag, per input (ms)', web)],
                ['Node drag, CPU with painting', 'ms', rows(blazor, 'Drag, CPU with painting (ms)', web)],
                ['Managed memory', 'MB', rows(blazorMemory, 'Managed memory (MB)', web)],
                ['Allocated, per drag move', 'KB', rows(blazorMemory, 'Drag, allocated per input (KB)', web)],
                ['Allocated, per pan input', 'KB', rows(blazorMemory, 'Pan, allocated per input (KB)', web)],
                ['Library download (Brotli)', 'KB', [{ rows: [['wpflow', Number(download[1])], ['zbd', Number(download[2])]] }]],
            ],
        },
    ];
    let y = 40;
    c.text(margin, y, 'wpflow compared, graph of 2000 nodes and 1999 edges', { size: 22, weight: 700, heading: true });
    y += 24;
    c.text(margin, y, 'Lower is better. Each panel has its own scale.', { fill: muted });
    for (const section of sections) {
        y += 38;
        c.text(margin, y, section.title, { size: 17, weight: 700, heading: true });
        y += 24;
        c.legend(margin, y, section.legend);
        y += 14;
        section.panels.forEach(([title, unit, groups], i) =>
            panel(c, margin + (i % 3) * (panelWidth + gap), y + Math.floor(i / 3) * (panelHeight + gap), panelWidth, panelHeight, title, unit, groups));
        y += Math.ceil(section.panels.length / 3) * (panelHeight + gap);
    }
    y += 10;
    for (const note of [partialNote, ...notes]) {
        y += 18;
        c.text(margin, y, note, { size: 12, fill: muted });
    }
    c.render(y + 20, 'assets/benchmark.png');
}

// ---------- Every measure of a platform, by graph size ----------

function details(title, measures, libraries, file, ...footer) {
    const width = 960, panelWidth = (width - 2 * margin - gap) / 2;
    const panelHeight = 40 + sizes.length * (20 + libraries.length * row) + 8;
    const c = canvas(width);
    let y = 40;
    c.text(margin, y, `${title}, by graph size`, { size: 22, weight: 700, heading: true });
    y += 24;
    c.text(margin, y, 'Lower is better. Each panel has its own scale.', { fill: muted });
    y += 28;
    c.legend(margin, y, libraries);
    y += 16;
    const names = Object.keys(measures);
    names.forEach((measure, i) => {
        const [, name, unit] = measure.match(/^(.*) \((\w+)\)$/);
        panel(c, margin + (i % 2) * (panelWidth + gap), y + Math.floor(i / 2) * (panelHeight + gap), panelWidth, panelHeight, name, unit,
            sizes.map(n => ({ title: `${n} nodes`, rows: libraries.map(l => barOf(measures, measure, n, l)) })));
    });
    y += Math.ceil(names.length / 2) * (panelHeight + gap) + 12;
    for (const note of footer) {
        c.text(margin, y, note, { size: 12, fill: muted });
        y += 18;
    }
    c.render(y + 2, file);
}

overview();
details('WPF', wpf, ['wpflow', 'wpflow-mvvm', 'wpflow-virt', 'nodify'], 'benchmarks/images/wpf.png', notes[0]);
details('WPF with the minimap', wpfMinimap, ['wpflow-minimap', 'nodify-minimap'], 'benchmarks/images/wpf-minimap.png', notes[0]);
details('WPF memory', wpfMemory, ['wpflow', 'wpflow-mvvm', 'wpflow-virt', 'nodify'], 'benchmarks/images/wpf-memory.png', partialNote, notes[0]);
details('Blazor WebAssembly', blazor, ['wpflow', 'wpflow-virt', 'zbd'], 'benchmarks/images/blazor.png', notes[1]);
details('Blazor WebAssembly memory', blazorMemory, ['wpflow', 'wpflow-virt', 'zbd'], 'benchmarks/images/blazor-memory.png', partialNote, notes[1]);
