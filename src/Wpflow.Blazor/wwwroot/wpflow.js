// JS bridge of Wpflow.Blazor: measurement of the nodes and the handles, wheel, pointer tracking during a gesture,
// touch pinch, browser keys to neutralize, image export. Everything else (state, gestures, rendering) is in C#, except
// the pinch while the fingers move (see "Pinch" below).

const roots = new WeakMap();

// HTML controls of a node: a press on them does not start a gesture (the node is only selected).
const INTERACTIVE = 'input,textarea,select,button,a,[contenteditable="true"]';
// Panels and toolbars placed on the graph: a press on them does not concern the graph.
const OVERLAY = '.wf-panel,.wf-toolbar,.wf-selection-toolbar';
const TEXT_INPUT ='input,textarea,select,[contenteditable="true"]';
// Movement (px) beyond which the pointer is captured; below it, it is a click or a double-click.
const CAPTURE_DISTANCE = 4;
// Time (ms) without a movement of a pinch after which the view is told where it is.
const PINCH_PAUSE = 200;

export function attach(root, dotnet) {
    const s = {
        root, dotnet,
        nodes: new Map(),      // id -> element
        pending: new Set(),    // ids to measure again
        soft: new Set(),       // among them, those whose only the content changed: sent if the measurement differs
        concealed: new Set(),  // ids without a size at their last measurement (held out of the layout)
        sent: new Map(),       // id -> last measurement sent (text)
        mutations: new Map(),  // id -> observer of the node's content
        raf: 0,
        rect: null,
        scale: [1, 1], // scale imposed by the parents
        pointerId: null,
        moveRaf: 0,
        lastMove: null,
        pointers: new Map(),   // pressed pointers (pinch)
        pinch: null,           // two fingers are down: where they started
        pinchRaf: 0,
        pinchPause: 0,
        shown: null,           // viewport displayed by a pinch, while the view has not drawn it itself
        drawn: null,           // viewport the background was drawn at by the view, while "shown" is set
        committed: null,       // last viewport sent to the view
        options: {
            preventScrolling: true, pinch: true, zoomOnScroll: true, panOnScroll: false,
            minZoom: 0.5, maxZoom: 2, translateExtent: null
        }
    };
    roots.set(root, s);
    // A single signal removes all the listeners at once (detach).
    s.listeners = new AbortController();
    const listen = (target, type, handler, options = {}) =>
        target.addEventListener(type, handler, { ...options, signal: s.listeners.signal });

    // On-screen position and layout size: a parent in `transform: scale()` changes the first, not the second.
    const sendRect = (force) => {
        if (!root.isConnected) return; // removed from the page (navigation): the .NET view may already be destroyed
        const r = root.getBoundingClientRect();
        const scaleX = ancestorScale(r.width, root.offsetWidth), scaleY = ancestorScale(r.height, root.offsetHeight);
        const next = [r.left, r.top, r.width / scaleX, r.height / scaleY];
        if (Math.abs(scaleX - s.scale[0]) > 0.0001 || Math.abs(scaleY - s.scale[1]) > 0.0001) {
            s.scale = [scaleX, scaleY];
            dotnet.invokeMethodAsync('OnRootScale', scaleX, scaleY);
            force = true;
        }
        if (!force && s.rect && next.every((v, i) => Math.abs(v - s.rect[i]) < 0.5)) return;
        s.rect = next;
        dotnet.invokeMethodAsync('OnRootRect', ...next);
    };

    s.ro = new ResizeObserver(entries => {
        for (const e of entries) {
            if (e.target === root) sendRect(false);
            else {
                const id = e.target.dataset.nodeId;
                if (id) queue(s, id);
            }
        }
    });
    s.ro.observe(root);

    const onScroll = () => sendRect(false);
    listen(window, 'scroll', onScroll, { capture: true });
    listen(window, 'resize', onScroll);
    // The view can move without changing size (content inserted above, transformed parent): its position is read again
    // when the pointer comes back to it and during a drag and drop, before the Blazor events, which use it.
    for (const type of ['pointerenter', 'dragenter', 'drop']) listen(root, type, onScroll, { capture: true });

    // Wheel: listened to here because preventDefault must be called by a non-passive listener.
    const onWheel = (e) => {
        if (e.target.closest && e.target.closest('.nowheel')) {
            // The wheel serves the element (minimap "zoomable"): the page does not scroll. The "wheel" listeners of
            // Blazor are passive, its "preventDefault" would have no effect there.
            if (e.target.closest('[data-wf-wheel]')) e.preventDefault();
            return;
        }
        const zoomKey = e.ctrlKey || e.metaKey;
        const handled = s.options.zoomOnScroll || s.options.panOnScroll || zoomKey;
        if (!handled && !s.options.preventScrolling) { // the page scrolls; the application is nevertheless notified
            if (s.options.paneScroll) dotnet.invokeMethodAsync('OnWheel', e.clientX, e.clientY, e.deltaX, e.deltaY, e.ctrlKey, e.shiftKey, e.metaKey, e.deltaMode);
            return;
        }
        e.preventDefault();
        sendRect(false);
        dotnet.invokeMethodAsync('OnWheel', e.clientX, e.clientY, e.deltaX, e.deltaY, e.ctrlKey, e.shiftKey, e.metaKey, e.deltaMode);
    };
    listen(root, 'wheel', onWheel, { passive: false });

    // The element that has the focus may disappear (node deleted with the keyboard or by its toolbar): the browser gives it
    // then back to the page, and Ctrl+Z would no longer reach the view. The root takes it back.
    let focused = null;
    listen(root, 'focusin', (e) => { focused = e.target; });
    listen(window, 'pointerdown', (e) => { if (!root.contains(e.target)) focused = null; }, { capture: true });
    listen(window, 'focusin', (e) => { if (!root.contains(e.target)) focused = null; }, { capture: true });
    s.focus = new MutationObserver(() => {
        if (!focused || focused.isConnected) return;
        focused = null;
        if (!document.activeElement || document.activeElement === document.body) root.focus({ preventScroll: true });
    });
    s.focus.observe(root, { childList: true, subtree: true });

    // Drop: without a cancelled "dragover", the browser never raises "drop". Done here: the preventDefault attribute of
    // Blazor has no effect when no handler listens to this event, and listening to one would send a message
    // per movement to Blazor Server.
    const allowDrop = (e) => e.preventDefault();
    listen(root, 'dragenter', allowDrop);
    listen(root, 'dragover', allowDrop);
    listen(root, 'drop', allowDrop); // the browser does not open what is dropped

    // Start of a gesture: runs before Blazor's event dispatcher (higher in the tree).
    const onDown = (e) => {
        flushLostRelease(); // a new press must not precede the end of the previous gesture
        s.pointers.set(e.pointerId, { x: e.clientX, y: e.clientY });
        if (s.pointers.size >= 2 && s.options.pinch) {
            // A second finger: the gesture in progress is cancelled, we switch to pinch.
            e.stopPropagation();
            if (s.pointerId !== null) {
                const id = s.pointerId;
                s.pointerId = null;
                try { root.releasePointerCapture(id); } catch { /* already released */ }
                dotnet.invokeMethodAsync('OnPointerUp', e.clientX, e.clientY, false, true);
            }
            movePinch(s); // a third finger: what the first two did is shown before starting again
            sendRect(false);
            startPinch(s);
            return;
        }

        if (e.button !== 0 && e.button !== 1 && e.button !== 2) return;
        const t = e.target;
        const closest = (sel) => (t.closest ? t.closest(sel) : null);
        let flags = 0;
        if (closest('.nodrag')) flags |= 1;
        const nodeEl = closest('.wf-node');
        if (nodeEl && nodeEl.dataset.dragHandle) {
            const h = nodeEl.dataset.dragHandle;
            const sel = /^[.#\[]/.test(h) ? h : '.' + h;
            let inside = false;
            try { inside = !!closest(sel) && nodeEl.contains(closest(sel)); } catch { /* invalid selector */ }
            if (!inside) flags |= 8; // outside the drag handle area: the node stays in place, dragging moves the view
        }
        if (closest('.nopan')) flags |= 2;
        // HTML control, panel or toolbar: the press is not a graph gesture (neither a click on the background, nor a zoom).
        if (closest(INTERACTIVE) || closest(OVERLAY)) flags |= 4;
        // Always sent: the flags of the previous press must not stay in memory.
        dotnet.invokeMethodAsync('OnPressInfo', flags);
        // Always sent for a node (even an empty one): the previous press must not stay in memory.
        if (nodeEl) dotnet.invokeMethodAsync('OnPressData', nodeEl.dataset.nodeId, targetData(t, nodeEl));
        if (flags & 4) return; // HTML control: the gesture is not followed, it keeps its behavior

        if (s.pointerId !== null) return;
        sendRect(false);
        s.pointerId = e.pointerId;
        s.downX = e.clientX;
        s.downY = e.clientY;
        s.buttonMask = e.button === 0 ? 1 : e.button === 1 ? 4 : 2;
        s.captured = false;
        if (e.button === 1) e.preventDefault();
    };
    const onMove = (e) => {
        const p = s.pointers.get(e.pointerId);
        if (p) { p.x = e.clientX; p.y = e.clientY; }
        if (s.pinch) { if (p) queuePinch(s); return; }
        if (e.pointerId !== s.pointerId) return;
        // The button is no longer pressed without any release having arrived (dialog box, other application):
        // the gesture is abandoned, otherwise it would follow the mouse until the next click.
        if (e.pointerType !== 'touch' && (e.buttons & s.buttonMask) === 0) {
            s.pointers.delete(e.pointerId);
            finish(e, true);
            return;
        }
        // The capture redirects click and dblclick to the root: it is only taken once the pointer has really
        // moved, so that a click or a double-click reaches the targeted node or edge.
        if (!s.captured && Math.hypot(e.clientX - s.downX, e.clientY - s.downY) > CAPTURE_DISTANCE) {
            s.captured = true;
            try { root.setPointerCapture(e.pointerId); } catch { /* pointer already released */ }
        }
        s.lastMove = e;
        if (s.moveRaf) return;
        s.moveRaf = requestAnimationFrame(() => {
            s.moveRaf = 0;
            if (s.pointerId !== null) sendMove();
        });
    };
    // Only one movement per frame is sent: the last one.
    const sendMove = () => {
        const m = s.lastMove;
        if (m) dotnet.invokeMethodAsync('OnPointerMove', m.clientX, m.clientY, m.shiftKey, m.ctrlKey || m.metaKey);
    };
    const onUp = (e) => {
        if (s.pinch && s.pointers.has(e.pointerId)) liftFromPinch(s, e.pointerId);
        else s.pointers.delete(e.pointerId);
        if (e.pointerId !== s.pointerId) return;
        finish(e, e.type === 'pointercancel');
    };
    // Blazor Server connection cut: the release is lost without the promise failing, and the gesture would remain in progress
    // on the server side. Until .NET has taken it into account, the end of the gesture is requested again; no effect if it received it.
    const flushLostRelease = () => {
        if (!s.release) return;
        const release = s.release;
        const done = () => { if (s.release === release) forgetRelease(); };
        dotnet.invokeMethodAsync('OnGestureLost').then(done, () => { /* still cut: retry later */ });
    };
    const forgetRelease = () => {
        clearInterval(s.release?.timer);
        s.release = null;
    };
    const awaitRelease = (call) => {
        forgetRelease();
        const release = {};
        s.release = release;
        let tries = 0;
        release.timer = setInterval(() => { if (++tries > 90) forgetRelease(); else flushLostRelease(); }, 2000);
        // Only a response clears the request; a rejection (connection cut, application exception) remains reported.
        call.then(() => { if (s.release === release) forgetRelease(); });
    };
    const finish = (e, cancelled) => {
        s.pointerId = null;
        // The movement still pending for a frame is sent before the release: on a loaded page, the gesture would stop
        // otherwise before the mouse (node or view lagging behind, connection lost).
        if (s.moveRaf) { cancelAnimationFrame(s.moveRaf); s.moveRaf = 0; sendMove(); }
        try { root.releasePointerCapture(e.pointerId); } catch { /* ignored */ }
        awaitRelease(dotnet.invokeMethodAsync('OnPointerUp', e.clientX, e.clientY, e.shiftKey, cancelled));
    };
    listen(root, 'pointerdown', onDown);
    // Only "mousedown" carries the click count; it follows "pointerdown", so it arrives after the press in the view.
    listen(root, 'mousedown', (e) => { if (e.button === 0 && e.detail === 2) dotnet.invokeMethodAsync('OnSecondPress'); }, { capture: true });
    // Rest of the gesture followed on the window: without capture, the pointer may leave the view before the first movement.
    listen(window, 'pointermove', onMove, { capture: true });
    listen(window, 'pointerup', onUp, { capture: true });
    listen(window, 'pointercancel', onUp, { capture: true });

    // Keyboard: input typed in a field is not processed by the graph; the graph's keys do not act on the page.
    // Propagation is not stopped: Blazor delegates the events higher in the tree, and the @onkeydown of
    // the application on its own fields would never fire. The view is notified before its own @onkeydown.
    const onKey = (e) => {
        const inField = !!(e.target.closest && e.target.closest(TEXT_INPUT));
        dotnet.invokeMethodAsync('OnKeyOrigin', inField);
        if (inField) return;
        const k = e.key;
        const ctrl = e.ctrlKey || e.metaKey;
        if (k === ' ' || k.startsWith('Arrow') || (ctrl && ['a', 'z', 'y'].includes(k.toLowerCase()))) e.preventDefault();
    };
    listen(root, 'keydown', onKey);

    sendRect(true);
}

/** The scale of an axis: `offsetWidth` is rounded to the pixel and ignores transformations. */
function ancestorScale(shown, layout) {
    return !shown || !layout || Math.abs(shown - layout) <= 1 ? 1 : shown / layout;
}

export function setOptions(root, options) {
    const s = roots.get(root);
    if (s) Object.assign(s.options, options);
}

export function detach(root) {
    const s = roots.get(root);
    if (!s) return;
    s.ro.disconnect();
    s.focus.disconnect();
    for (const m of s.mutations.values()) m.disconnect();
    s.listeners.abort();
    clearInterval(s.release?.timer);
    if (s.raf) cancelAnimationFrame(s.raf);
    if (s.pinchRaf) cancelAnimationFrame(s.pinchRaf);
    clearTimeout(s.pinchPause);
    roots.delete(root);
}

/** The data-* attributes of the pressed element and of its parents within the node (node excluded); the closest one wins. */
function targetData(target, nodeEl) {
    const data = {};
    for (let el = target; el && el !== nodeEl; el = el.parentElement) {
        for (const a of el.attributes || []) {
            if (!a.name.startsWith('data-')) continue;
            const key = a.name.slice(5);
            if (!Object.hasOwn(data, key)) data[key] = a.value;
        }
    }
    return data;
}

function pinchState(s) {
    const [a, b] = [...s.pointers.values()];
    return { dist: Math.hypot(a.x - b.x, a.y - b.y), cx: (a.x + b.x) / 2, cy: (a.y + b.y) / 2 };
}

// ---------- Pinch ----------
// While two fingers move, the view is moved here and .NET is not involved: a render of the view at each movement, plus
// the round trip of Blazor Server, left a large graph with a few frames per second. The layer and the background are
// transformed once per frame; the view is told the resulting viewport when the fingers pause or lift.

function startPinch(s) {
    s.pinch = { start: pinchState(s), view: null }; // "view": the viewport the pinch starts from, read at its first movement
}

// The browser raises one "pointermove" per finger, both before the next frame: reading them there never mixes a finger
// that has moved with one that has not.
function queuePinch(s) {
    if (s.pinchRaf) return;
    s.pinchRaf = requestAnimationFrame(() => {
        s.pinchRaf = 0;
        movePinch(s);
    });
}

// Measured from where the pinch started, as d3-zoom does: the flow point that was between the fingers stays between
// them, and past a zoom limit the fingers must come back to it before the zoom follows them again.
function movePinch(s) {
    if (s.pinchRaf) { cancelAnimationFrame(s.pinchRaf); s.pinchRaf = 0; }
    const pinch = s.pinch;
    if (!pinch || !s.rect) return;
    const from = pinch.start, to = pinchState(s);
    if (!pinch.view && from.dist === to.dist && from.cx === to.cx && from.cy === to.cy) return;
    if (from.dist === 0) { pinch.start = to; return; }
    const base = pinch.view ??= s.shown ?? displayedView(s);
    if (!base) return;
    const zoom = Math.max(s.options.minZoom, Math.min(s.options.maxZoom, base.zoom * to.dist / from.dist));
    const k = zoom / base.zoom;
    const [fx, fy] = inView(s, from), [tx, ty] = inView(s, to);
    showView(s, clampToExtent(s, { x: tx - (fx - base.x) * k, y: ty - (fy - base.y) * k, zoom }));
}

function liftFromPinch(s, pointerId) {
    movePinch(s); // the movement still waiting for a frame, with both fingers
    s.pointers.delete(pointerId);
    if (s.pointers.size >= 2) {
        startPinch(s); // other fingers remain: the pinch goes on from their positions
        return;
    }
    s.pinch = null;
    commitPinch(s);
}

/** The middle of the fingers in layout pixels of the view, as `Rel` in C#. */
function inView(s, fingers) {
    return [(fingers.cx - s.rect[0]) / s.scale[0], (fingers.cy - s.rect[1]) / s.scale[1]];
}

const layerOf = (s) => s.root.querySelector(':scope > .wf-viewport');

function displayedView(s) {
    const m = /translate\(\s*([-\d.e+]+)px(?:,\s*([-\d.e+]+)px)?\s*\)\s*scale\(\s*([-\d.e+]+)/.exec(layerOf(s)?.style.transform ?? '');
    return m ? { x: Number(m[1]), y: Number(m[2] ?? 0), zoom: Number(m[3]) } : null;
}

/** `ViewportMath.ClampToExtent` (`translateExtent`): the view does not show beyond the extent, or is centered on it. */
function clampToExtent(s, view) {
    const extent = s.options.translateExtent;
    if (!extent) return view;
    const [x, y, width, height] = extent, k = view.zoom;
    const shift = (d0, d1) => d1 > d0 ? (d0 + d1) / 2 : Math.min(0, d0) || Math.max(0, d1);
    return {
        x: view.x + k * shift(-view.x / k - x, (s.rect[2] - view.x) / k - x - width),
        y: view.y + k * shift(-view.y / k - y, (s.rect[3] - view.y) / k - y - height),
        zoom: k
    };
}

function showView(s, view) {
    const shown = s.shown ?? displayedView(s);
    if (shown && shown.x === view.x && shown.y === view.y && shown.zoom === view.zoom) return;
    s.drawn ??= shown;
    s.shown = view;
    paint(s);
    clearTimeout(s.pinchPause);
    s.pinchPause = setTimeout(() => commitPinch(s), PINCH_PAUSE);
}

function paint(s) {
    const v = s.shown, d = s.drawn ?? v;
    layerOf(s).style.transform = `translate(${v.x}px, ${v.y}px) scale(${v.zoom})`;
    // The background was drawn for another viewport: its pattern is moved as the layer is from that one.
    const k = v.zoom / d.zoom;
    for (const pattern of s.root.querySelectorAll(':scope > .wf-background > pattern'))
        pattern.setAttribute('patternTransform', `matrix(${k} 0 0 ${k} ${v.x - d.x * k} ${v.y - d.y * k})`);
}

function commitPinch(s) {
    clearTimeout(s.pinchPause);
    const view = s.shown;
    if (!view || s.committed === view) return;
    s.committed = view;
    // A rejection (connection cut) leaves the graph as displayed: the next pinch starts from there.
    s.dotnet.invokeMethodAsync('OnPinchView', view.x, view.y, view.zoom).then(() => drawnByView(s, view), () => { s.committed = null; });
}

/** The view has rendered the viewport it was told. */
function drawnByView(s, view) {
    if (s.shown === view) { // it takes the display back
        s.shown = s.drawn = null;
        for (const pattern of s.root.querySelectorAll(':scope > .wf-background > pattern')) pattern.removeAttribute('patternTransform');
    } else if (s.shown) { // the fingers moved on meanwhile, and the render put the older viewport back
        s.drawn = view;
        paint(s);
    }
}

export function observeNode(root, id) {
    const s = roots.get(root);
    if (s) observe(s, id, root.querySelector('[data-node-id="' + CSS.escape(id) + '"]'));
}

/** The same for many nodes: their elements are found in one pass over the graph. */
export function observeNodes(root, ids) {
    const s = roots.get(root);
    if (!s) return;
    const elements = new Map();
    for (const el of root.querySelectorAll('[data-node-id]'))
        if (!elements.has(el.dataset.nodeId)) elements.set(el.dataset.nodeId, el);
    for (const id of ids) observe(s, id, elements.get(id));
}

function observe(s, id, el) {
    if (!el || s.nodes.get(id) === el) return;
    const old = s.nodes.get(id);
    if (old) s.ro.unobserve(old);
    s.nodes.set(id, el);
    s.ro.observe(el);
    watchContent(s, id, el);
    queue(s, id);
}

// Handles can be added, removed or moved without the size of the node changing (reordered columns):
// the ResizeObserver does not see it. The style and classes of the node itself (movement, selection) are ignored.
function watchContent(s, id, el) {
    s.mutations.get(id)?.disconnect();
    const observer = new MutationObserver(records => {
        if (records.some(r => r.target !== el || r.type === 'childList')) queue(s, id, true);
    });
    observer.observe(el, {
        childList: true, subtree: true, characterData: true, attributes: true,
        attributeFilter: ['class', 'style', 'hidden', 'data-handleid', 'data-type', 'data-position',
            'data-connectable', 'data-connectable-start', 'data-connectable-end']
    });
    s.mutations.set(id, observer);
}

export function unobserveNodes(root, ids) {
    const s = roots.get(root);
    if (s) for (const id of ids) unobserve(s, id);
}

function unobserve(s, id) {
    const el = s.nodes.get(id);
    if (el) s.ro.unobserve(el);
    s.nodes.delete(id);
    s.mutations.get(id)?.disconnect();
    s.mutations.delete(id);
    s.sent.delete(id);
    s.concealed.delete(id);
}

/**
 * Resolves once a frame has been painted and what was waiting for it has run, the measurements of the nodes included.
 * A hidden page paints nothing: the timer then resolves.
 */
export function nextFrame() {
    return new Promise(resolve => {
        const hidden = setTimeout(resolve, 250);
        requestAnimationFrame(() => requestAnimationFrame(() => {
            clearTimeout(hidden);
            setTimeout(resolve);
        }));
    });
}

/** Forces a new measurement (handles added or moved without a size change of the node). */
export function remeasure(root, id) {
    const s = roots.get(root);
    if (!s) return;
    s.concealed.delete(id); // asked for: sent even if the node is only back in the layout
    queue(s, id);
}

function queue(s, id, contentOnly = false) {
    if (!contentOnly) s.soft.delete(id);
    else if (!s.pending.has(id)) s.soft.add(id);
    s.pending.add(id);
    if (s.raf) return;
    s.raf = requestAnimationFrame(() => {
        s.raf = 0;
        const batch = [];
        for (const nid of s.pending) {
            const el = s.nodes.get(nid);
            if (el && el.isConnected) {
                const m = measure(el, nid);
                if (!m) {
                    s.concealed.add(nid);
                    continue;
                }
                const text = JSON.stringify(m, (key, v) => typeof v === 'number' ? Math.round(v * 10) / 10 : v);
                // Back in the layout as it was: nothing to tell, the view kept its measurement.
                const back = s.concealed.delete(nid);
                if ((back || s.soft.has(nid)) && s.sent.get(nid) === text) continue;
                s.sent.set(nid, text);
                batch.push(m);
            }
        }
        s.pending.clear();
        s.soft.clear();
        const series = messages(batch);
        series.forEach((message, i) => {
            // "more": the view waits for the last message to apply all the measurements at once.
            if (i < series.length - 1) for (const node of message) node.more = true;
            s.dotnet.invokeMethodAsync('OnMeasured', message);
        });
    });
}

// Blazor Server refuses a message of more than 32 KB (SignalR default setting) and then cuts the circuit: a few
// dozens of nodes with several handles are enough. The margin covers the envelope and non-ASCII identifiers.
const MESSAGE_LIMIT = 12000;

/** Splits the measurements into messages; a node that is too big on its own is cut by handles (`partial`: the rest arrives). */
function messages(batch) {
    const result = [];
    let current = [], size = 0;
    const add = (part, length) => {
        if (current.length && size + length > MESSAGE_LIMIT) {
            result.push(current);
            current = [];
            size = 0;
        }
        current.push(part);
        size += length;
    };

    for (const node of batch) {
        const nodeLength = JSON.stringify(node).length;
        if (nodeLength <= MESSAGE_LIMIT) {
            add(node, nodeLength);
            continue;
        }

        let handles = [], length = 0;
        for (const handle of node.handles) {
            const l = JSON.stringify(handle).length;
            if (handles.length && length + l > MESSAGE_LIMIT / 2) {
                const part = { ...node, handles, partial: true };
                add(part, JSON.stringify(part).length);
                handles = [];
                length = 0;
            }
            handles.push(handle);
            length += l;
        }
        const tail = { ...node, handles };
        add(tail, JSON.stringify(tail).length);
    }

    if (current.length) result.push(current);
    return result;
}

function measure(el, id) {
    const w = el.offsetWidth, h = el.offsetHeight;
    if (!w || !h) return null;
    const nr = el.getBoundingClientRect();
    // Viewport zoom (offsetWidth ignores transformations). A rotation enlarges the rectangle of the node: the scale is
    // then read on the layer.
    let k = nr.width / w || 1;
    const turned = /rotate\((-?[\d.]+)deg\)/.exec(el.style.transform);
    if (turned) {
        const viewport = el.closest('.wf-viewport');
        k = viewport.getBoundingClientRect().width / (viewport.offsetWidth || 1) || 1;
    }
    const angle = turned ? Number(turned[1]) * Math.PI / 180 : 0;
    const cos = Math.cos(angle), sin = Math.sin(angle);
    const handles = [];
    for (const he of el.querySelectorAll('.wf-handle')) {
        const r = he.getBoundingClientRect();
        let x = (r.left - nr.left) / k, y = (r.top - nr.top) / k, width = r.width / k, height = r.height / k;
        if (turned) {
            // The handles are announced in the unrotated node (as in WPF): the displayed center is brought back by rotating
            // backwards around the center of the node, which is also that of its bounding rectangle.
            const dx = (r.left + r.width / 2 - nr.left - nr.width / 2) / k;
            const dy = (r.top + r.height / 2 - nr.top - nr.height / 2) / k;
            width = he.offsetWidth;
            height = he.offsetHeight;
            x = w / 2 + dx * cos + dy * sin - width / 2;
            y = h / 2 - dx * sin + dy * cos - height / 2;
        }

        handles.push({
            id: he.dataset.handleid || null,
            type: he.dataset.type,
            position: he.dataset.position,
            x,
            y,
            width,
            height,
            connectable: he.dataset.connectable !== 'false',
            connectableStart: he.dataset.connectableStart !== 'false',
            connectableEnd: he.dataset.connectableEnd !== 'false'
        });
    }
    return { id, width: w, height: h, handles };
}

const svgBlob = (svg) => new Blob([svg], { type: 'image/svg+xml' });

/** Rasterizes to PNG the SVG image at the address `src`, at the given size (x `scale`), otherwise at its own. */
async function toPng(src, scale, width, height) {
    const img = new Image();
    await new Promise((resolve, reject) => {
        img.onload = resolve;
        img.onerror = () => reject(new Error('capture impossible'));
        img.src = src;
    });
    const canvas = document.createElement('canvas');
    canvas.width = Math.max(1, Math.round((width ?? img.width) * scale));
    canvas.height = Math.max(1, Math.round((height ?? img.height) * scale));
    canvas.getContext('2d').drawImage(img, 0, 0, canvas.width, canvas.height);
    return new Promise(resolve => canvas.toBlob(resolve, 'image/png'));
}

function download(blob, filename) {
    const a = document.createElement('a');
    a.href = URL.createObjectURL(blob);
    a.download = filename;
    a.click();
    setTimeout(() => URL.revokeObjectURL(a.href), 1000);
}

/** Downloads an image: `.svg` as is, otherwise rasterized (PNG) at the requested scale. */
export async function saveImage(svg, filename, scale) {
    let blob = svgBlob(svg);
    if (!filename.toLowerCase().endsWith('.svg')) {
        const url = URL.createObjectURL(blob);
        try {
            blob = await toPng(url, scale);
        } finally {
            URL.revokeObjectURL(url);
        }
    }
    download(blob, filename);
}

/** Top-left corner and size of an element (page pixels). */
export function rectOf(el) {
    const r = el.getBoundingClientRect();
    return [r.left, r.top, r.width, r.height];
}

/**
 * Captures the actual rendering of the graph (nodes with custom content, styles, theme): the layer is cloned with its computed styles,
 * placed in an SVG (foreignObject) then rasterized (PNG) or saved as is (SVG). The area (x, y, w, h) is in flow coordinates.
 */
export async function saveImageFromDom(root, x, y, w, h, filename, scale) {
    const viewport = root.querySelector('.wf-viewport');
    const clone = viewport.cloneNode(true);
    const originals = [viewport, ...viewport.querySelectorAll('*')];
    const copies = [clone, ...clone.querySelectorAll('*')];
    originals.forEach((el, i) => {
        const cs = getComputedStyle(el);
        let css = '';
        for (const p of cs) css += p + ':' + cs.getPropertyValue(p) + ';';
        copies[i].setAttribute('style', css);
    });
    // Handles, toolbars and reconnection anchors are editing aids: not in the image.
    for (const el of clone.querySelectorAll('.wf-resizer,.wf-rotator,.wf-toolbar,.wf-selection-toolbar,.wf-edge-anchor,.wf-selection-box')) el.remove();
    clone.style.transform = 'translate(' + (-x) + 'px,' + (-y) + 'px)';

    const background = getComputedStyle(root).backgroundColor;
    const wrapper = document.createElement('div');
    wrapper.setAttribute('style', 'position:relative;overflow:hidden;width:' + w + 'px;height:' + h + 'px;background:' + background);
    wrapper.appendChild(clone);
    const xhtml = new XMLSerializer().serializeToString(wrapper);
    const svg = '<svg xmlns="http://www.w3.org/2000/svg" width="' + w + '" height="' + h + '"><foreignObject width="100%" height="100%">' + xhtml + '</foreignObject></svg>';

    // A "data:" address and not a blob: a foreignObject loaded from a blob would make the canvas unreadable.
    download(filename.toLowerCase().endsWith('.svg')
        ? svgBlob(svg)
        : await toPng('data:image/svg+xml;charset=utf-8,' + encodeURIComponent(svg), scale, w, h), filename);
}
