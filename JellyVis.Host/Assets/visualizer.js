// JellyVis – visualizer.js

window.addEventListener('DOMContentLoaded', () => {

    const canvas = document.getElementById('visualizerCanvas');
    const status = document.getElementById('status');

    let visualizer      = null;
    let allPresets      = {};
    let latestFft       = new Uint8Array(512);
    let latestWave      = new Uint8Array(1024);
    let latestWaveFloat = new Float32Array(1024); // for ScriptProcessor
    let sensitivity     = 1.0;
    let currentPresetId = null;
    let audioCtx        = null;
    let initDone        = false;

    // Preset queued from C# before init completes
    let pendingPresetId = null;

    // -------------------------------------------------------------------------
    // Messaging
    // -------------------------------------------------------------------------
    function send(obj) {
        if (window.chrome && window.chrome.webview)
            window.chrome.webview.postMessage(JSON.stringify(obj));
    }

    // -------------------------------------------------------------------------
    // Drag / resize / double-click / right-click
    // -------------------------------------------------------------------------
    const EDGE = 10;
    let dragState     = null;
    let lastClickTime = 0;

    function getEdge(x, y) {
        const w = window.innerWidth, h = window.innerHeight;
        const l = x <= EDGE, r = x >= w - EDGE, t = y <= EDGE, b = y >= h - EDGE;
        if (t && l) return 'top-left';
        if (t && r) return 'top-right';
        if (b && l) return 'bottom-left';
        if (b && r) return 'bottom-right';
        if (l) return 'left';   if (r) return 'right';
        if (t) return 'top';    if (b) return 'bottom';
        return null;
    }

    function edgeCursor(edge) {
        if (!edge) return 'default';
        if (edge === 'left' || edge === 'right')  return 'ew-resize';
        if (edge === 'top'  || edge === 'bottom') return 'ns-resize';
        if (edge === 'top-left' || edge === 'bottom-right') return 'nwse-resize';
        return 'nesw-resize';
    }

    document.addEventListener('contextmenu', e => {
        e.preventDefault();
        send({ type: 'randomPreset' });
    });

    document.addEventListener('mousedown', e => {
        if (e.button !== 0) return;
        const now = Date.now();
        if (now - lastClickTime < 400) {
            send({ type: 'toggleFullscreen' });
            lastClickTime = 0;
            dragState = null;
            return;
        }
        lastClickTime = now;
        const edge = getEdge(e.clientX, e.clientY);
        dragState = { type: edge ? 'resize' : 'move', edge,
                      startScreenX: e.screenX, startScreenY: e.screenY };
        e.preventDefault();
    });

    document.addEventListener('mousemove', e => {
        if (!dragState) {
            document.body.style.cursor = edgeCursor(getEdge(e.clientX, e.clientY));
            return;
        }
        const dx = e.screenX - dragState.startScreenX;
        const dy = e.screenY - dragState.startScreenY;
        if (dx === 0 && dy === 0) return;
        dragState.startScreenX = e.screenX;
        dragState.startScreenY = e.screenY;

        if (dragState.type === 'move') {
            send({ type: 'moveBy', dx, dy });
            return;
        }
        const edge = dragState.edge;
        let dw = 0, dh = 0, pdx = 0, pdy = 0;
        if (edge.includes('right'))  dw =  dx;
        if (edge.includes('left'))  { dw = -dx; pdx = dx; }
        if (edge.includes('bottom')) dh =  dy;
        if (edge.includes('top'))   { dh = -dy; pdy = dy; }
        send({ type: 'resizeBy', dw, dh, pdx, pdy });
    });

    document.addEventListener('mouseup', e => {
        if (e.button === 0) dragState = null;
    });

    // -------------------------------------------------------------------------
    // Visualizer
    // -------------------------------------------------------------------------
    let fadeTimer = null;
    function setStatus(text) {
        if (!status) return;
        status.style.transition = 'none';
        status.style.opacity = '1';
        status.innerText = text;
        if (fadeTimer) clearTimeout(fadeTimer);
        fadeTimer = setTimeout(() => {
            status.style.transition = 'opacity 1.5s ease';
            status.style.opacity = '0';
        }, 2500);
    }

    function sizeCanvas() {
        const w = window.innerWidth  || 320;
        const h = window.innerHeight || 180;
        canvas.width  = w;
        canvas.height = h;
        return { w, h };
    }

    function ensureAudio() {
        if (audioCtx) { if (audioCtx.state === 'suspended') audioCtx.resume(); return audioCtx; }
        try { audioCtx = new (window.AudioContext || window.webkitAudioContext)(); } catch(e) {}
        return audioCtx;
    }

    function init() {
        try {
            allPresets = butterchurnPresets.getPresets
                ? butterchurnPresets.getPresets()
                : butterchurnPresets;

            const keys = Object.keys(allPresets);
            if (!keys.length) { setStatus('No presets'); return; }

            const { w, h } = sizeCanvas();
            const ctx = ensureAudio() || new AudioContext();

            // Use Butterchurn's internal AudioContext so connectAudio works
            const internalCtx = ctx;

            // ScriptProcessor feeds our PCM wave data into Butterchurn's audio pipeline
            const bufferSize = 1024;
            const scriptNode = internalCtx.createScriptProcessor(bufferSize, 0, 1);
            scriptNode.onaudioprocess = function(e) {
                const output = e.outputBuffer.getChannelData(0);
                for (let i = 0; i < bufferSize; i++)
                    output[i] = Math.max(-1, Math.min(1, (latestWaveFloat[i] || 0) * sensitivity));
            };

            const analyser = internalCtx.createAnalyser();
            analyser.fftSize = 2048;
            scriptNode.connect(analyser);
            // Do NOT connect analyser to destination — we want silent analysis only

            visualizer = window._jv.visualizer = butterchurn.createVisualizer(internalCtx, canvas, {
                width: w, height: h,
                pixelRatio: window.devicePixelRatio || 1,
                textureRatio: 1,
            });

            visualizer.connectAudio(analyser);

            initDone = true;

            // If C# already sent a preset before we were ready, load it now
            if (pendingPresetId && allPresets[pendingPresetId]) {
                visualizer.loadPreset(allPresets[pendingPresetId], 0);
                currentPresetId = pendingPresetId;
                setStatus(pendingPresetId.substring(0, 60));
                pendingPresetId = null;
            } else {
                visualizer.loadPreset(allPresets[keys[0]], 0);
            }

            (function frame() {
                if (visualizer) visualizer.render();
                requestAnimationFrame(frame);
            })();

            // Tell C# we're fully ready — poll until chrome.webview is available
            function sendReady() {
                if (window.chrome && window.chrome.webview) {
                    window.chrome.webview.postMessage({ type: 'jsReady' });
                } else {
                    setTimeout(sendReady, 100);
                }
            }
            sendReady();

        } catch(e) { setStatus('Init error: ' + e.message); }
    }

    function loadPreset(id) {
        if (!initDone) {
            // Queue it — init hasn't run yet
            pendingPresetId = id;
            return;
        }
        const preset = allPresets[id];
        if (!preset || !visualizer) return;
        visualizer.loadPreset(preset, 2.0);
        currentPresetId = id;
        setStatus(id.substring(0, 60));
        send({ type: 'presetChanged', id });
    }

    // -------------------------------------------------------------------------
    // Messages from C#
    // -------------------------------------------------------------------------
    // Expose globals for DevTools inspection
    window._jv = { audioFrames: 0, lastEnergy: 0 };

    function handleMessage(data) {
        if (!data?.type) return;
        switch (data.type) {
            case 'audioFrame':
                ensureAudio();
                window._jv.audioFrames++;
                if (Array.isArray(data.fft)) {
                    const len = data.fft.length;
                    if (latestFft.length !== len) latestFft = new Uint8Array(len);
                    let energy = 0;
                    // Per-frame normalized input (0-1). Apply sqrt curve to spread range.
                    latestFft[0] = 0; // skip DC bin
                    for (let i = 1; i < len; i++) {
                        const v = Math.sqrt(data.fft[i]) * 255;
                        latestFft[i] = Math.min(255, v | 0);
                        energy += latestFft[i];
                    }
                    window._jv.peak = data.fft[1];
                    let lowEnergy = 0;
                    for (let i = 1; i < Math.min(128, len); i++) lowEnergy += latestFft[i];
                    window._jv.lastEnergy = Math.round(lowEnergy / 127);
                    window._jv.lastEnergy = Math.round(energy / len);
                }
                if (Array.isArray(data.wave)) {
                    const wlen = data.wave.length;
                    if (latestWave.length !== wlen) latestWave = new Uint8Array(wlen);
                    if (latestWaveFloat.length !== wlen) latestWaveFloat = new Float32Array(wlen);
                    for (let i = 0; i < wlen; i++) {
                        latestWave[i] = Math.min(255, (data.wave[i] * 255) | 0);
                        // Convert 0-1 range back to -1 to 1 PCM for ScriptProcessor
                        latestWaveFloat[i] = (data.wave[i] * 2.0) - 1.0;
                    }
                }
                break;
            case 'presetList':
                // Just informational — presets come from butterchurnPresets directly
                break;
            case 'setPreset':
                loadPreset(data.id);
                break;
            case 'setSensitivity':
                sensitivity = data.value ?? 1.0;
                break;
            case 'resize':
                const { w, h } = sizeCanvas();
                if (visualizer) visualizer.setRendererSize(w, h);
                break;
        }
    }

    function parseMessage(raw) {
        if (typeof raw === 'string') {
            try { return JSON.parse(raw); } catch { return null; }
        }
        return raw; // already an object
    }

    if (window.chrome?.webview)
        window.chrome.webview.addEventListener('message', e => handleMessage(parseMessage(e.data)));
    window.addEventListener('message', e => handleMessage(parseMessage(e.data)));

    // Init after scripts are definitely parsed
    setTimeout(init, 100);
});
