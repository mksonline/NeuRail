// NeuRail's canvases: the workflow's (attach, DEC-004) and the ontology graph's (attachGraph, DEC-125). Blazor renders the cards, the ports and one <g> per link; this module owns
// everything that follows the pointer, so a drag never re-renders Blazor: panning and zooming the world, moving a card
// until it is dropped, the line that follows the pointer while linking, and the link curves, which depend on where the
// cards' ports are laid out. It reports only finished gestures to .NET.

const minZoom = 0.25;
// The ontology graph goes further out: a large one is mostly closed boxes, which stay readable.
const graphMinZoom = 0.05;
const maxZoom = 2;

// The room a closed box's tile takes on the ontology graph, with the gap for the arrows between two of them.
const tileWidth = 190;
const tileHeight = 140;

// How near an input, in screen pixels, a dragged link is pulled onto it; once snapped, it lets go only further out,
// so the line doesn't flicker between neighbouring inputs.
const snapReach = 56;
const snapRelease = 76;
const snapBias = 8;

/**
 * Attaches the canvas behaviour to a canvas element.
 * @param {HTMLElement} root The canvas element; it contains `.world` with the cards and `svg.links`.
 * @param {any} dotnet The .NET object that receives NodeMoved, ViewportChanged, LinkDropped, LinkReleased,
 *     PickerDismissed, BackgroundClicked and DeletePressed.
 * @param {{ x: number, y: number, zoom: number, grid: number, locked: boolean, compatible: Record<string, string[]> }} options
 * @returns {object} The controller .NET calls back.
 */
export function attach(root, dotnet, options) {
    const world = root.querySelector(".world");
    const svg = root.querySelector("svg.links");
    let view = { x: options.x, y: options.y, zoom: options.zoom };
    let locked = !!options.locked;
    const grid = options.grid || 24;
    const minFrame = options.minFrame || { width: 336, height: 216 };
    const compatible = options.compatible || {};
    let gesture = null;
    // The line of a link dropped on the empty canvas, kept while .NET shows the widget picker for it.
    let pending = null;
    // The link under the pointer, with its ports marked and its chip shown.
    let hovered = null;
    const tip = root.querySelector(".link-tip");
    let notifyTimer = 0;
    let frame = 0;

    const apply = () => {
        world.style.transform = `translate(${view.x}px, ${view.y}px) scale(${view.zoom})`;
        const size = grid * view.zoom;
        root.style.backgroundSize = `${size}px ${size}px`;
        root.style.backgroundPosition = `${view.x}px ${view.y}px`;
    };

    const notifyViewport = () => {
        clearTimeout(notifyTimer);
        notifyTimer = setTimeout(() => dotnet.invokeMethodAsync("ViewportChanged", view.x, view.y, view.zoom), 250);
    };

    // A point in the page, in canvas (world) coordinates.
    const toWorld = (clientX, clientY) => clientToWorld(root, view, clientX, clientY);

    // The centre of a port handle, in world coordinates.
    const centreOf = element => {
        const box = element.getBoundingClientRect();
        return toWorld(box.left + box.width / 2, box.top + box.height / 2);
    };

    const curve = (from, to) => {
        const bend = Math.max(40, Math.abs(to.x - from.x) / 2);
        return `M ${from.x} ${from.y} C ${from.x + bend} ${from.y}, ${to.x - bend} ${to.y}, ${to.x} ${to.y}`;
    };

    const outPort = (node, port) => root.querySelector(`[data-node="${CSS.escape(node)}"] [data-port-out="${CSS.escape(port)}"]`);

    const inPort = (node, port, name) => {
        const card = `[data-node="${CSS.escape(node)}"]`;
        const handle = `[data-port-in="${CSS.escape(port)}"]`;
        return (name && root.querySelector(`${card} ${handle}[data-port-name="${CSS.escape(name)}"]`))
            || root.querySelector(`${card} ${handle}:not([data-port-name])`);
    };

    // Draws one link from its ports' places; links whose ports aren't rendered are hidden.
    const draw = group => {
        const [fromNode, fromPort] = split(group.dataset.from);
        const [toNode, toPort] = split(group.dataset.to);
        const start = outPort(fromNode, fromPort);
        const end = inPort(toNode, toPort, group.dataset.name);
        if (!start || !end) {
            group.style.display = "none";
            return;
        }

        group.style.display = "";
        const d = curve(centreOf(start), centreOf(end));
        for (const path of group.querySelectorAll("path")) {
            path.setAttribute("d", d);
        }

        const button = root.querySelector(`[data-link-delete="${CSS.escape(group.dataset.link)}"]`);
        if (button) {
            const path = group.querySelector("path");
            const middle = path.getPointAtLength(path.getTotalLength() / 2);
            button.style.left = `${middle.x}px`;
            button.style.top = `${middle.y}px`;
        }
    };

    const refresh = () => {
        cancelAnimationFrame(frame);
        frame = 0;
        if (hovered && !hovered.group.isConnected) {
            unhover();
        }

        for (const group of svg.querySelectorAll("g[data-link]")) {
            draw(group);
        }
    };

    const refreshSoon = () => {
        if (!frame) {
            frame = requestAnimationFrame(refresh);
        }
    };

    // The links of a card with their ends' positions now, and which ends move with the card.
    // The links of a card, or of a set of cards moving together (a frame's), with their ends as they are now.
    const endsOf = nodes => endsOfAll(new Set([nodes]));
    const endsOfAll = moving => [...svg.querySelectorAll("g[data-link]")]
        .filter(group => moving.has(split(group.dataset.from)[0]) || moving.has(split(group.dataset.to)[0]))
        .map(group => {
            const [fromNode, fromPort] = split(group.dataset.from);
            const [toNode, toPort] = split(group.dataset.to);
            const start = outPort(fromNode, fromPort);
            const end = inPort(toNode, toPort, group.dataset.name);
            return start && end
                ? { group, paths: [...group.querySelectorAll("path")], from: centreOf(start), to: centreOf(end), movesFrom: moving.has(fromNode), movesTo: moving.has(toNode) }
                : null;
        })
        .filter(end => end);

    const moveCard = move => {
        for (const card of move.cards ?? [move.card]) {
            card.style.transform = `translate(${move.dx}px, ${move.dy}px)`;
        }

        for (const end of move.links) {
            const from = end.movesFrom ? { x: end.from.x + move.dx, y: end.from.y + move.dy } : end.from;
            const to = end.movesTo ? { x: end.to.x + move.dx, y: end.to.y + move.dy } : end.to;
            const d = curve(from, to);
            for (const path of end.paths) {
                path.setAttribute("d", d);
            }
        }
    };

    // The input port under the pointer, or the nearest one within reach, so a drop needn't hit the small dot exactly;
    // a drop on a port's row counts as a drop on its port.
    const nearestInPort = (clientX, clientY) => {
        const under = document.elementFromPoint(clientX, clientY);
        const direct = under?.closest("[data-port-in]")
            || under?.closest(".port-row, .entry")?.querySelector("[data-port-in]");
        if (direct) {
            return direct;
        }

        let best = null;
        let bestDistance = 28;
        for (const handle of root.querySelectorAll("[data-port-in]")) {
            const box = handle.getBoundingClientRect();
            const distance = Math.hypot(box.left + box.width / 2 - clientX, box.top + box.height / 2 - clientY);
            if (distance < bestDistance) {
                best = handle;
                bestDistance = distance;
            }
        }

        return best;
    };

    // Every input with its colour and whether the dragged output can link to it (the right data type, on another
    // card); the ones it can't take are dimmed.
    const startTargets = (dataType, node) => {
        const accepted = compatible[dataType] || [dataType];
        return [...root.querySelectorAll("[data-port-in]")].map(handle => {
            const ok = accepted.includes(handle.dataset.type) && handle.closest("[data-node]")?.dataset.node !== node;
            handle.classList.add(ok ? "compatible" : "incompatible");
            return { handle, row: handle.closest(".entry, .port-row"), ok, colour: getComputedStyle(handle).getPropertyValue("--port").trim() };
        });
    };

    // Where the inputs and their rows are on screen, read when the drag starts and after a zoom, so a pointer move
    // only compares numbers.
    const measureTargets = link => {
        for (const target of link.targets) {
            const box = target.handle.getBoundingClientRect();
            target.x = box.left + box.width / 2;
            target.y = box.top + box.height / 2;
            target.box = target.row?.getBoundingClientRect() ?? null;
        }
    };

    // The input a link dropped here would go to: the one whose row the pointer is on, else the nearest within reach,
    // keeping the current one until the pointer clearly leaves it. Inputs that can take the link win over nearer ones
    // that can't; one that can't is returned only when nothing else is near, so the line can show it is refused.
    const pick = (link, clientX, clientY) => {
        const onRow = link.targets.find(target => target.box
            && clientX >= target.box.left - 12 && clientX <= target.box.right && clientY >= target.box.top && clientY <= target.box.bottom);
        if (onRow) {
            return onRow;
        }

        let best = null;
        let refused = null;
        let bestDistance = Infinity;
        let refusedDistance = Infinity;
        for (const target of link.targets) {
            const current = target === link.snap;
            const distance = Math.hypot(target.x - clientX, target.y - clientY);
            if (distance > (current ? snapRelease : snapReach)) {
                continue;
            }

            // The current input counts as a little nearer, so it changes only when another is clearly nearer.
            const score = distance - (current ? snapBias : 0);
            if (target.ok && score < bestDistance) {
                best = target;
                bestDistance = score;
            } else if (!target.ok && score < refusedDistance) {
                refused = target;
                refusedDistance = score;
            }
        }

        return best || refused;
    };

    const setSnap = (link, target) => {
        if (link.snap === target) {
            return;
        }

        if (link.snap) {
            link.snap.handle.classList.remove("snap", "refused");
            link.snap.row?.classList.remove("snap-row");
        }

        link.snap = target;
        link.preview.classList.toggle("snapped", !!target?.ok);
        link.preview.classList.toggle("refused", !!target && !target.ok);
        if (target) {
            target.handle.classList.add(target.ok ? "snap" : "refused");
            link.preview.style.setProperty("--port", target.colour);
            if (target.ok && target.row) {
                target.row.style.setProperty("--port", target.colour);
                target.row.classList.add("snap-row");
            }
        }
    };

    // Draws the line being dragged: to the input it would snap to, or to the pointer.
    const drawPreview = link => {
        link.frame = 0;
        setSnap(link, pick(link, link.pointerX, link.pointerY));
        const end = link.snap?.ok ? toWorld(link.snap.x, link.snap.y) : toWorld(link.pointerX, link.pointerY);
        link.preview.setAttribute("d", curve(link.start, end));
    };

    const clearTargets = () => {
        for (const element of root.querySelectorAll(".compatible, .incompatible, .snap, .refused, .snap-row, .source")) {
            element.classList.remove("compatible", "incompatible", "snap", "refused", "snap-row", "source");
        }
    };

    const clearPending = () => {
        pending?.remove();
        pending = null;
    };

    // A link dropped away from every card: the line stays to the drop point and .NET offers the widgets that can
    // take it, in a picker placed beside the point and kept inside the canvas.
    const release = (link, clientX, clientY) => {
        const box = root.getBoundingClientRect();
        const point = toWorld(clientX, clientY);
        link.preview.classList.remove("snapped", "refused");
        link.preview.setAttribute("d", curve(link.start, point));
        pending = link.preview;
        const left = Math.max(8, Math.min(clientX - box.left + 12, root.clientWidth - 268));
        const top = Math.max(8, Math.min(clientY - box.top - 24, root.clientHeight - 340));
        dotnet.invokeMethodAsync("LinkReleased", link.node, link.port, point.x, point.y, left, top);
    };

    const unhover = () => {
        if (hovered) {
            for (const end of hovered.ends) {
                end.classList.remove("link-end");
            }

            hovered = null;
        }

        if (tip) {
            tip.hidden = true;
        }
    };

    const placeTip = event => {
        if (tip) {
            const box = root.getBoundingClientRect();
            // Beside the pointer, on its left near the canvas's right edge.
            const left = event.clientX - box.left + 14;
            tip.style.left = `${left + tip.offsetWidth > root.clientWidth - 8 ? left - 28 - tip.offsetWidth : left}px`;
            tip.style.top = `${event.clientY - box.top + 14}px`;
        }
    };

    // Over a link: its two ports grow and a chip says what it joins.
    const onPointerOver = event => {
        const group = gesture ? null : event.target.closest?.("g[data-link]");
        if (group === hovered?.group) {
            return;
        }

        unhover();
        if (!group) {
            return;
        }

        const [fromNode, fromPort] = split(group.dataset.from);
        const [toNode, toPort] = split(group.dataset.to);
        hovered = { group, ends: [outPort(fromNode, fromPort), inPort(toNode, toPort, group.dataset.name)].filter(end => end) };
        for (const end of hovered.ends) {
            end.classList.add("link-end");
        }

        if (tip) {
            tip.textContent = group.dataset.label || "";
            tip.hidden = !tip.textContent;
            placeTip(event);
        }
    };

    // Linking from the keyboard: Enter on a focused output, then the arrow keys go through the inputs that can take
    // it (the line follows, the canvas pans to show each one, and each takes the focus so a screen reader names it);
    // Enter links, Escape or Tab stops. With no input to go to, the widget picker opens beside the output.
    const startKeyLink = portOut => {
        unhover();
        const node = portOut.closest("[data-node]").dataset.node;
        const preview = document.createElementNS("http://www.w3.org/2000/svg", "path");
        preview.classList.add("link-preview");
        svg.appendChild(preview);
        portOut.classList.add("source");
        const link = {
            kind: "keys",
            node,
            port: portOut.dataset.portOut,
            source: portOut,
            start: centreOf(portOut),
            preview,
            targets: startTargets(portOut.dataset.type, node),
            snap: null,
            index: 0,
        };
        measureTargets(link);
        const choices = link.targets.filter(target => target.ok).sort((a, b) => a.y - b.y || a.x - b.x);
        if (choices.length === 0) {
            clearTargets();
            const box = portOut.getBoundingClientRect();
            release(link, box.right + 80, box.top + box.height / 2);
            return;
        }

        link.choices = choices.map(target => target.handle);
        gesture = link;
        chooseKeyTarget(link, 0);
    };

    const chooseKeyTarget = (link, index) => {
        link.index = (index + link.choices.length) % link.choices.length;
        const handle = link.choices[link.index];
        let target = link.targets.find(candidate => candidate.handle === handle);
        const box = root.getBoundingClientRect();
        const margin = 60;
        const dx = Math.max(0, box.left + margin - target.x) - Math.max(0, target.x - (box.right - margin));
        const dy = Math.max(0, box.top + margin - target.y) - Math.max(0, target.y - (box.bottom - margin));
        if (dx || dy) {
            view.x += dx;
            view.y += dy;
            apply();
            notifyViewport();
            measureTargets(link);
            target = link.targets.find(candidate => candidate.handle === handle);
        }

        setSnap(link, target);
        link.preview.setAttribute("d", curve(link.start, toWorld(target.x, target.y)));
        handle.focus({ preventScroll: true });
    };

    const endKeyLink = (link, commit) => {
        gesture = null;
        link.preview.remove();
        const target = link.snap;
        clearTargets();
        link.source.focus({ preventScroll: true });
        if (commit && target) {
            target.handle.classList.add("linked");
            setTimeout(() => target.handle.classList.remove("linked"), 400);
            dotnet.invokeMethodAsync("LinkDropped", link.node, link.port, target.handle.closest("[data-node]").dataset.node,
                target.handle.dataset.portIn, target.handle.dataset.portName || null);
        }
    };

    const onKeyLinkKey = event => {
        const link = gesture;
        if (event.key === "ArrowDown" || event.key === "ArrowRight") {
            event.preventDefault();
            chooseKeyTarget(link, link.index + 1);
        } else if (event.key === "ArrowUp" || event.key === "ArrowLeft") {
            event.preventDefault();
            chooseKeyTarget(link, link.index - 1);
        } else if (event.key === "Enter" || event.key === " ") {
            event.preventDefault();
            endKeyLink(link, true);
        } else if (event.key === "Escape") {
            event.preventDefault();
            endKeyLink(link, false);
        } else if (event.key === "Tab") {
            endKeyLink(link, false);
        }
    };

    const onPointerDown = event => {
        if (event.button !== 0) {
            return;
        }

        if (gesture?.kind === "keys") {
            endKeyLink(gesture, false);
        }

        if (pending && !event.target.closest(".link-picker")) {
            clearPending();
            dotnet.invokeMethodAsync("PickerDismissed");
        }

        unhover();

        const portOut = event.target.closest("[data-port-out]");
        const handle = event.target.closest("[data-drag-handle]");
        const card = event.target.closest("[data-node]");
        const frameGrip = event.target.closest("[data-frame-handle], [data-frame-resize]");
        if (portOut) {
            const node = portOut.closest("[data-node]").dataset.node;
            const preview = document.createElementNS("http://www.w3.org/2000/svg", "path");
            preview.classList.add("link-preview");
            svg.appendChild(preview);
            portOut.classList.add("source");
            gesture = {
                kind: "link",
                node,
                port: portOut.dataset.portOut,
                start: centreOf(portOut),
                startX: event.clientX,
                startY: event.clientY,
                preview,
                targets: startTargets(portOut.dataset.type, node),
                snap: null,
                frame: 0,
            };
            measureTargets(gesture);
        } else if (handle && card && !locked && !event.target.closest("input, textarea, button, [role='button']")) {
            gesture = {
                kind: "move",
                card,
                node: card.dataset.node,
                left: parseFloat(card.style.left) || 0,
                top: parseFloat(card.style.top) || 0,
                startX: event.clientX,
                startY: event.clientY,
                links: endsOf(card.dataset.node),
                dx: 0,
                dy: 0,
                frame: 0,
                moved: false,
            };
        } else if (frameGrip && !locked) {
            // A frame's header moves the frame with its widgets; its corner resizes it (R2.17).
            const box = frameGrip.closest("[data-frame]");
            const members = (box.dataset.members || "").split(" ").filter(id => id)
                .map(id => world.querySelector(`[data-node="${CSS.escape(id)}"]`)).filter(member => member);
            gesture = {
                kind: frameGrip.hasAttribute("data-frame-resize") ? "resize" : "frame",
                box,
                id: box.dataset.frame,
                cards: [box, ...members],
                members,
                left: parseFloat(box.style.left) || 0,
                top: parseFloat(box.style.top) || 0,
                width: box.offsetWidth,
                height: box.offsetHeight,
                startX: event.clientX,
                startY: event.clientY,
                links: endsOfAll(new Set(members.map(member => member.dataset.node))),
                dx: 0,
                dy: 0,
                frame: 0,
                moved: false,
            };
        } else if (!card && !event.target.closest("[data-link], [data-link-delete], [data-frame-handle], [data-frame-resize], .canvas-overlay")) {
            gesture = { kind: "pan", startX: event.clientX, startY: event.clientY, x: view.x, y: view.y, moved: false };
            root.classList.add("panning");
        } else {
            return;
        }

        // preventDefault keeps the browser from selecting text, which also keeps the focus where it was: move it to
        // the canvas, so a field being edited commits its value and Delete reaches the canvas.
        root.setPointerCapture(event.pointerId);
        event.preventDefault();
        root.focus({ preventScroll: true });
    };

    const onPointerMove = event => {
        if (!gesture) {
            if (hovered) {
                placeTip(event);
            }

            return;
        }

        if (gesture.kind === "pan") {
            view.x = gesture.x + event.clientX - gesture.startX;
            view.y = gesture.y + event.clientY - gesture.startY;
            gesture.moved = true;
            apply();
        } else if (gesture.kind === "resize") {
            const resize = gesture;
            resize.dx = (event.clientX - resize.startX) / view.zoom;
            resize.dy = (event.clientY - resize.startY) / view.zoom;
            resize.moved = true;
            resize.frame ||= requestAnimationFrame(() => {
                resize.frame = 0;
                resize.box.style.width = `${Math.max(minFrame.width, resize.width + resize.dx)}px`;
                resize.box.style.height = `${Math.max(minFrame.height, resize.height + resize.dy)}px`;
            });
        } else if (gesture.kind === "move" || gesture.kind === "frame") {
            // A transform moves the card without a new layout, and the links' ends are offsets of positions read once
            // at the start, so a move reads nothing from the page; at most one update is drawn per frame.
            gesture.dx = (event.clientX - gesture.startX) / view.zoom;
            gesture.dy = (event.clientY - gesture.startY) / view.zoom;
            gesture.moved = true;
            const move = gesture;
            move.frame ||= requestAnimationFrame(() => {
                move.frame = 0;
                moveCard(move);
            });
        } else {
            const link = gesture;
            link.pointerX = event.clientX;
            link.pointerY = event.clientY;
            link.frame ||= requestAnimationFrame(() => drawPreview(link));
        }
    };

    const onPointerUp = event => {
        if (!gesture) {
            return;
        }

        const done = gesture;
        gesture = null;
        root.classList.remove("panning");
        if (root.hasPointerCapture(event.pointerId)) {
            root.releasePointerCapture(event.pointerId);
        }

        if (done.kind === "pan") {
            if (done.moved) {
                notifyViewport();
            } else {
                dotnet.invokeMethodAsync("BackgroundClicked");
            }
        } else if (done.kind === "move") {
            cancelAnimationFrame(done.frame);
            if (!done.moved) {
                // The pointer capture keeps the click from the card, so a press without a move selects it here.
                dotnet.invokeMethodAsync("NodeClicked", done.node);
                return;
            }

            const left = Math.round((done.left + done.dx) / grid) * grid;
            const top = Math.round((done.top + done.dy) / grid) * grid;
            done.card.style.transform = "";
            done.card.style.left = `${left}px`;
            done.card.style.top = `${top}px`;
            for (const end of done.links) {
                draw(end.group);
            }

            dotnet.invokeMethodAsync("NodeMoved", done.node, left, top);
        } else if (done.kind === "frame" || done.kind === "resize") {
            cancelAnimationFrame(done.frame);
            if (!done.moved) {
                return;
            }

            if (done.kind === "resize") {
                const width = Math.round(Math.max(minFrame.width, done.width + done.dx) / grid) * grid;
                const height = Math.round(Math.max(minFrame.height, done.height + done.dy) / grid) * grid;
                done.box.style.width = `${width}px`;
                done.box.style.height = `${height}px`;
                dotnet.invokeMethodAsync("FrameResized", done.id, width, height);
                return;
            }

            // The frame snaps to the grid, and its widgets move by as much, as the model moves them.
            const left = Math.round((done.left + done.dx) / grid) * grid;
            const top = Math.round((done.top + done.dy) / grid) * grid;
            for (const box of done.cards) {
                box.style.transform = "";
                box.style.left = `${(parseFloat(box.style.left) || 0) + left - done.left}px`;
                box.style.top = `${(parseFloat(box.style.top) || 0) + top - done.top}px`;
            }

            for (const end of done.links) {
                draw(end.group);
            }

            dotnet.invokeMethodAsync("FrameMoved", done.id, left, top);
        } else {
            cancelAnimationFrame(done.frame);
            const snapped = pick(done, event.clientX, event.clientY);
            clearTargets();
            const target = snapped?.handle ?? nearestInPort(event.clientX, event.clientY);
            const targetNode = target?.closest("[data-node]")?.dataset.node;
            const onCard = document.elementFromPoint(event.clientX, event.clientY)?.closest("[data-node], .canvas-overlay");
            if (!target && !onCard && Math.hypot(event.clientX - done.startX, event.clientY - done.startY) > 30) {
                release(done, event.clientX, event.clientY);
                return;
            }

            done.preview.remove();
            if (snapped?.ok) {
                // The input settles back from its snapped size; the class goes once the animation has played.
                target.classList.add("linked");
                setTimeout(() => target.classList.remove("linked"), 400);
            }

            if (target && targetNode) {
                dotnet.invokeMethodAsync("LinkDropped", done.node, done.port, targetNode, target.dataset.portIn, target.dataset.portName || null);
            }
        }
    };

    const onWheel = event => {
        if (event.target.closest("textarea, .canvas-overlay, .mud-popover, .approval")) {
            return;
        }

        event.preventDefault();
        const box = root.getBoundingClientRect();
        zoomAt(event.clientX - box.left, event.clientY - box.top, Math.exp(-event.deltaY * 0.0015));
    };

    // Delete removes the selection, except while typing in a field of a card; Enter on an output starts linking.
    const onKeyDown = event => {
        if (gesture?.kind === "keys") {
            onKeyLinkKey(event);
            return;
        }

        const portOut = event.target.closest?.("[data-port-out]");
        if (portOut && !gesture && (event.key === "Enter" || event.key === " ")) {
            event.preventDefault();
            startKeyLink(portOut);
            return;
        }

        if ((event.key === "Delete" || event.key === "Backspace")
            && !event.target.closest("input, textarea, select, [contenteditable='true'], .mud-popover, .approval")) {
            event.preventDefault();
            dotnet.invokeMethodAsync("DeletePressed");
        }
    };

    const zoomAt = (px, py, factor) => {
        view = zoomedAt(view, px, py, factor);
        apply();
        notifyViewport();
        if (gesture?.kind === "link") {
            measureTargets(gesture);
        }
    };

    root.addEventListener("pointerdown", onPointerDown);
    root.addEventListener("pointermove", onPointerMove);
    root.addEventListener("pointerup", onPointerUp);
    root.addEventListener("pointercancel", onPointerUp);
    root.addEventListener("wheel", onWheel, { passive: false });
    root.addEventListener("keydown", onKeyDown);
    root.addEventListener("pointerover", onPointerOver);
    root.addEventListener("pointerleave", unhover);
    const resized = new ResizeObserver(refreshSoon);
    resized.observe(world);
    const observeCards = () => {
        for (const card of world.querySelectorAll("[data-node]")) {
            resized.observe(card);
        }
    };

    apply();

    return {
        /** Redraws every link, observing new cards; .NET calls it after each render. */
        refresh: () => {
            observeCards();
            refresh();
        },
        /** Zooms by a factor around the middle of the canvas. */
        zoomBy: factor => zoomAt(root.clientWidth / 2, root.clientHeight / 2, factor),
        /** Fits every card into view, with a margin, at most at 100%. */
        fit: () => {
            const cards = [...world.querySelectorAll("[data-node]")];
            view = fitted(root, cards.map(card => ({
                left: card.offsetLeft, top: card.offsetTop, right: card.offsetLeft + card.offsetWidth, bottom: card.offsetTop + card.offsetHeight,
            })));
            apply();
            notifyViewport();
        },
        /** Brings a widget's field or port, or its card, or a frame into view, and gives a field the focus. */
        show: (node, property, port, frame) => {
            const card = node && world.querySelector(`[data-node="${CSS.escape(node)}"]`);
            const field = card && property && card.querySelector(`[data-field="${CSS.escape(property)}"]`);
            const shown = field
                || (card && port && card.querySelector(`[data-port-in="${CSS.escape(port)}"], [data-port-out="${CSS.escape(port)}"]`))
                || card
                || (frame && world.querySelector(`[data-frame="${CSS.escape(frame)}"]`));
            if (!shown) {
                return;
            }

            const [box, area, margin] = [shown.getBoundingClientRect(), root.getBoundingClientRect(), 24];
            const fits = (start, end, from, to) => start >= from + margin && end <= to - margin;
            if (!fits(box.left, box.right, area.left, area.right) || !fits(box.top, box.bottom, area.top, area.bottom)) {
                // Its middle to the middle; what is taller or wider than the canvas starts at the edge.
                view = {
                    ...view,
                    x: view.x + Math.max(area.left + margin, area.left + (area.width - box.width) / 2) - box.left,
                    y: view.y + Math.max(area.top + margin, area.top + (area.height - box.height) / 2) - box.top,
                };
                apply();
                notifyViewport();
            }

            field?.querySelector("input:not([type=hidden]), textarea, select, button, [tabindex]")?.focus({ preventScroll: true });
        },
        /** The centre of the visible canvas, in world coordinates, where a clicked widget goes. */
        centre: () => toWorld(root.getBoundingClientRect().left + root.clientWidth / 2, root.getBoundingClientRect().top + root.clientHeight / 2),
        /** A point in the page in world coordinates, for a widget dropped from the panel. */
        toWorld: (clientX, clientY) => toWorld(clientX, clientY),
        /** Stops or allows moving cards; panning and zooming still work. */
        setLocked: value => {
            locked = !!value;
        },
        /** Removes the line of a link dropped on the canvas, once its picker closes, and gives the canvas the focus. */
        clearPending: () => {
            clearPending();
            root.focus({ preventScroll: true });
        },
        /** Detaches every listener. */
        dispose: () => {
            clearTimeout(notifyTimer);
            cancelAnimationFrame(frame);
            resized.disconnect();
            root.removeEventListener("pointerdown", onPointerDown);
            root.removeEventListener("pointermove", onPointerMove);
            root.removeEventListener("pointerup", onPointerUp);
            root.removeEventListener("pointercancel", onPointerUp);
            root.removeEventListener("wheel", onWheel);
            root.removeEventListener("keydown", onKeyDown);
            root.removeEventListener("pointerover", onPointerOver);
            root.removeEventListener("pointerleave", unhover);
        },
    };
}

/**
 * Attaches the ontology graph's behaviour: panning, zooming, circles and boxes that move with their arrows, and the arrows'
 * curves, worked out from numbers alone, so a move reads nothing from the page. It reports only finished gestures to .NET.
 * @param {HTMLElement} root The canvas element. Its `.world` holds `button[data-node]` (a circle: `data-r`, `left`, `top`),
 *     `g[data-link]` in `svg.links` (`data-from`, `data-to`, `data-lane`, `data-lanes`), `button[data-chip]` per link, and
 *     `div[data-box]` (`data-members`, a JSON list of circles) with its `[data-box-handle]`. A `[data-link-handle]` starts a
 *     link from its circle, `[data-near]` moves with the circle it names, and `[data-own]` is a plain button or field that
 *     the pointer's gestures leave alone.
 *     `[data-fixed]` on a circle keeps it where it is, `[data-tile]` on one keeps its size on the screen at any zoom, and
 *     `[data-lens]` is the frame on the small map that follows the view.
 * @param {any} dotnet The .NET object that receives NodeMoved, NodeClicked, NodeDoubleClicked, LinkClicked, LinkDrawn,
 *     BoxMoved, BackgroundClicked, EscapePressed, BackgroundDoubleClicked, ArrowPressed, DeletePressed and ViewportChanged.
 * @param {{ grid: number, edge: number, top: number }} options The grid, and how far a box reaches past its circles' centres.
 * @returns {object} The controller .NET calls back.
 */
export function attachGraph(root, dotnet, options) {
    const world = root.querySelector(".world");
    const svg = root.querySelector("svg.links");
    const grid = options.grid || 24;
    const calm = matchMedia("(prefers-reduced-motion: reduce)");
    let view = { x: 0, y: 0, zoom: 1 };
    let circles = new Map();
    let links = [];
    let boxes = [];
    let gesture = null;
    // A link being drawn: the circle it leaves, the one it would go to, and its line. It is dragged, or it follows the
    // pointer from click to click, or the arrow keys.
    let linking = null;
    let lastClick = null;
    let fitWhenShown = true;
    let drawn = false;
    let notifyTimer = 0;
    let firstTimer = 0;
    let glide = 0;
    let lens = null;
    let shownZoom = 0;
    let room = Infinity;

    const apply = () => {
        world.style.transform = `translate(${view.x}px, ${view.y}px) scale(${view.zoom})`;
        // Far out, every second dot goes, and every second of those: closer than this they are a grey wash.
        let size = grid * view.zoom;
        while (size < 12) {
            size *= 2;
        }

        root.style.backgroundSize = `${size}px ${size}px`;
        root.style.backgroundPosition = `${view.x}px ${view.y}px`;
        if (lens) {
            lens.setAttribute("x", -view.x / view.zoom);
            lens.setAttribute("y", -view.y / view.zoom);
            lens.setAttribute("width", root.clientWidth / view.zoom);
            lens.setAttribute("height", root.clientHeight / view.zoom);
            // Nothing to find when all of it is in sight.
            lens.closest(".mini").style.visibility = [...circles.values()].every(sees) ? "hidden" : "";
        }

        if (shownZoom !== view.zoom) {
            shownZoom = view.zoom;
            // Too small to read: the names stay, the small print goes.
            root.classList.toggle("far", view.zoom < 0.6);
            const steady = links.filter(link => circles.get(link.from)?.tile || circles.get(link.to)?.tile);
            if (steady.length > 0) {
                sizeTiles();
                steady.forEach(draw);
            }
        }
    };

    const sees = circle => {
        const x = circle.x * view.zoom + view.x;
        const y = circle.y * view.zoom + view.y;
        const r = circle.r * view.zoom;
        return x - r >= 0 && y - r >= 0 && x + r <= root.clientWidth && y + r <= root.clientHeight;
    };

    // A tile and what hangs on it are as large on the screen at 20% as at 100%, so a closed box can always be read, as long as
    // they have room beside each other.
    const grownAt = zoom => Math.max(1, Math.min(1 / Math.min(1, zoom), room));

    const sizeTiles = () => {
        const grown = grownAt(view.zoom);
        world.style.setProperty("--steady", grown);
        for (const circle of circles.values()) {
            if (circle.tile) {
                circle.r = circle.tile * grown;
            }
        }
    };

    const notifyViewport = () => {
        clearTimeout(notifyTimer);
        notifyTimer = setTimeout(() => dotnet.invokeMethodAsync("ViewportChanged", view.x, view.y, view.zoom), 250);
    };

    const stopGlide = () => {
        cancelAnimationFrame(glide);
        glide = 0;
    };

    // Moves the view to another one in 250 ms, or at once for someone who asked for less motion.
    const goTo = (target, smooth = true) => {
        stopGlide();
        if (!smooth || calm.matches) {
            view = target;
            apply();
            notifyViewport();
            return;
        }

        const from = view;
        const start = performance.now();
        const step = now => {
            const t = Math.min(1, (now - start) / 250);
            const eased = 1 - (1 - t) ** 3;
            view = {
                x: from.x + (target.x - from.x) * eased,
                y: from.y + (target.y - from.y) * eased,
                zoom: from.zoom + (target.zoom - from.zoom) * eased,
            };
            apply();
            glide = t < 1 ? requestAnimationFrame(step) : 0;
            if (t === 1) {
                notifyViewport();
            }
        };
        glide = requestAnimationFrame(step);
    };

    const centredOn = (x, y, zoom = view.zoom) => ({ x: root.clientWidth / 2 - x * zoom, y: root.clientHeight / 2 - y * zoom, zoom });

    const fittedAt = zoom => fitted(root, [
        ...[...circles.values()].map(circle => {
            const r = circle.tile ? circle.tile * grownAt(zoom) : circle.r;
            return circle.tile ? { left: circle.x - r, top: circle.y - r, right: circle.x + r, bottom: circle.y + r }
                : { left: circle.x - r - 40, top: circle.y - r - 76, right: circle.x + r + 40, bottom: circle.y + r + 24 };
        }),
        ...boxes.map(box => extent(box)).filter(box => box),
    ], graphMinZoom);

    // Tiles take more of the graph the further out the view is, so the zoom that fits them is found in a few steps.
    const fit = smooth => {
        let target = fittedAt(1);
        for (let i = 0; i < 6 && target.zoom < 1; i++) {
            target = fittedAt(target.zoom);
        }

        goTo(target, smooth);
    };

    // Reads what Blazor rendered: where the circles are, and which arrows, chips and boxes go with them.
    const read = () => {
        circles = new Map([...world.querySelectorAll("[data-node]")].map(element => {
            const r = parseFloat(element.dataset.r) || 52;
            // A circle is placed by its corner and a tile by its middle, since it grows as the view gets smaller.
            const tile = element.dataset.tile !== undefined ? r : 0;
            const off = tile ? 0 : r;
            return [element.dataset.node, { element, r, tile, off, fixed: element.dataset.fixed !== undefined, near: [], x: (parseFloat(element.style.left) || 0) + off, y: (parseFloat(element.style.top) || 0) + off }];
        }));
        const tiles = [...circles.values()].filter(circle => circle.tile);
        room = Math.min(...tiles.flatMap((one, i) => tiles.slice(i + 1).map(other => Math.max(Math.abs(one.x - other.x) / tileWidth, Math.abs(one.y - other.y) / tileHeight))));
        sizeTiles();
        // What sits on a circle's edge moves with it.
        for (const element of world.querySelectorAll("[data-near]")) {
            const circle = circles.get(element.dataset.near);
            circle?.near.push({ element, dx: (parseFloat(element.style.left) || 0) - circle.x, dy: (parseFloat(element.style.top) || 0) - circle.y });
        }
        const chips = new Map([...world.querySelectorAll("[data-chip]")].map(chip => [chip.dataset.chip, chip]));
        links = [...svg.querySelectorAll("g[data-link]")].map(group => ({
            group,
            paths: [...group.querySelectorAll("path")],
            chip: chips.get(group.dataset.link),
            from: group.dataset.from,
            to: group.dataset.to,
            lane: Number(group.dataset.lane) || 0,
            lanes: Number(group.dataset.lanes) || 1,
        }));
        lens = root.querySelector("[data-lens]");
        boxes = [...world.querySelectorAll("[data-box]")].map(element => ({ element, source: element.dataset.box, members: JSON.parse(element.dataset.members || "[]") }));
    };

    // How far a straight arrow must bend to pass the circles that lie on its way.
    const around = (from, to, start, end) => {
        const length = Math.hypot(end.x - start.x, end.y - start.y) || 1;
        const ux = (end.x - start.x) / length;
        const uy = (end.y - start.y) / length;
        let bend = 0;
        for (const [name, circle] of circles) {
            if (name === from || name === to) {
                continue;
            }

            const along = (circle.x - start.x) * ux + (circle.y - start.y) * uy;
            const across = (circle.y - start.y) * ux - (circle.x - start.x) * uy;
            if (along > 0 && along < length && Math.abs(across) < circle.r + 12) {
                const needed = circle.r + 28 + Math.abs(across);
                if (needed > Math.abs(bend)) {
                    bend = across > 0 ? -needed : needed;
                }
            }
        }

        return bend;
    };

    // An arrow's curve from rim to rim, and where its chip goes. Loops sit above and below their circle in turn, each further
    // out than the last: the sides belong to the arrows that go to other circles.
    const route = link => {
        const start = circles.get(link.from);
        const end = circles.get(link.to);
        if (!start || !end) {
            return null;
        }

        const place = link.lane - (link.lanes - 1) / 2;
        if (link.from === link.to) {
            const angle = link.lane % 2 === 0 ? -Math.PI / 2 : Math.PI / 2;
            const reach = start.r + 76 + Math.floor(link.lane / 2) * 44;
            const at = (turn, distance) => ({ x: start.x + Math.cos(angle + turn) * distance, y: start.y + Math.sin(angle + turn) * distance });
            const a = at(-0.42, start.r);
            const b = at(-0.42, reach);
            const c = at(0.42, reach);
            const d = at(0.42, start.r + 2);
            return { d: `M ${a.x} ${a.y} C ${b.x} ${b.y}, ${c.x} ${c.y}, ${d.x} ${d.y}`, x: (a.x + 3 * b.x + 3 * c.x + d.x) / 8, y: (a.y + 3 * b.y + 3 * c.y + d.y) / 8 };
        }

        // The side a lane bends to must not depend on which way its arrow points.
        const [first, second] = link.from < link.to ? [start, end] : [end, start];
        const length = Math.hypot(second.x - first.x, second.y - first.y) || 1;
        const normal = { x: -(second.y - first.y) / length, y: (second.x - first.x) / length };
        // Chips are wider than they are tall, so arrows that run up and down need more room between them.
        const bend = place * (52 + 84 * Math.abs(normal.x)) + (Math.abs(place) < 0.5 ? around(link.from, link.to, first, second) : 0);
        const middle = { x: (start.x + end.x) / 2 + normal.x * bend * 2, y: (start.y + end.y) / 2 + normal.y * bend * 2 };
        const rim = (circle, gap) => {
            const reach = Math.hypot(middle.x - circle.x, middle.y - circle.y) || 1;
            return { x: circle.x + (middle.x - circle.x) / reach * (circle.r + gap), y: circle.y + (middle.y - circle.y) / reach * (circle.r + gap) };
        };
        const a = rim(start, 0);
        const b = rim(end, 2);
        return { d: `M ${a.x} ${a.y} Q ${middle.x} ${middle.y}, ${b.x} ${b.y}`, x: (a.x + 2 * middle.x + b.x) / 4, y: (a.y + 2 * middle.y + b.y) / 4 };
    };

    const draw = link => {
        const found = route(link);
        link.group.style.display = found ? "" : "none";
        if (found) {
            for (const path of link.paths) {
                path.setAttribute("d", found.d);
            }
        }

        if (link.chip) {
            link.chip.style.display = found ? "" : "none";
            if (found) {
                link.at = { x: found.x, y: found.y };
                link.chip.style.left = `${found.x}px`;
                link.chip.style.top = `${found.y}px`;
            }
        }
    };

    const extent = box => {
        const inside = box.members.map(name => circles.get(name)).filter(circle => circle);
        return inside.length === 0 ? null : {
            left: Math.min(...inside.map(circle => circle.x)) - options.edge,
            top: Math.min(...inside.map(circle => circle.y)) - options.top,
            right: Math.max(...inside.map(circle => circle.x)) + options.edge,
            bottom: Math.max(...inside.map(circle => circle.y)) + options.edge,
        };
    };

    const drawBox = box => {
        const size = extent(box);
        box.element.style.display = size ? "" : "none";
        if (size) {
            box.element.style.left = `${size.left}px`;
            box.element.style.top = `${size.top}px`;
            box.element.style.width = `${size.right - size.left}px`;
            box.element.style.height = `${size.bottom - size.top}px`;
        }
    };

    const show = () => {
        if (fitWhenShown && circles.size > 0 && root.clientWidth > 0) {
            fitWhenShown = false;
            fit(false);
        }
    };

    // Moves the gesture's circles, with their arrows and boxes, to where the pointer has taken them.
    const place = move => {
        for (const item of move.items) {
            item.circle.x = item.x + move.dx;
            item.circle.y = item.y + move.dy;
            item.circle.element.style.left = `${item.circle.x - item.circle.off}px`;
            item.circle.element.style.top = `${item.circle.y - item.circle.off}px`;
            for (const near of item.circle.near) {
                near.element.style.left = `${item.circle.x + near.dx}px`;
                near.element.style.top = `${item.circle.y + near.dy}px`;
            }
        }

        move.links.forEach(draw);
        move.boxes.forEach(drawBox);
    };

    const moving = names => {
        const set = new Set(names);
        return {
            items: names.map(name => circles.get(name)).filter(circle => circle).map(circle => ({ circle, x: circle.x, y: circle.y })),
            links: links.filter(link => set.has(link.from) || set.has(link.to)),
            boxes: boxes.filter(box => box.members.some(name => set.has(name))),
            dx: 0,
            dy: 0,
        };
    };

    const snapped = value => Math.round(value / grid) * grid;

    // Ends a move of one circle or of a box: on the grid, then told to .NET.
    const settle = (kind, name, move) => {
        if (kind === "node") {
            const item = move.items[0];
            move.dx = snapped(item.x + move.dx) - item.x;
            move.dy = snapped(item.y + move.dy) - item.y;
            place(move);
            links.forEach(draw);
            dotnet.invokeMethodAsync("NodeMoved", name, item.circle.x, item.circle.y);
        } else {
            move.dx = snapped(move.dx);
            move.dy = snapped(move.dy);
            place(move);
            links.forEach(draw);
            dotnet.invokeMethodAsync("BoxMoved", name, move.dx, move.dy);
        }
    };

    const startLink = (name, dragged) => {
        stopLink();
        const line = document.createElementNS("http://www.w3.org/2000/svg", "path");
        line.classList.add("drawing");
        svg.appendChild(line);
        linking = { from: name, to: null, line, dragged, away: false };
        root.classList.add("linking");
        circles.get(name)?.element.classList.add("source");
    };

    const stopLink = () => {
        linking?.line.remove();
        linking = null;
        root.classList.remove("linking");
        for (const element of world.querySelectorAll(".node.source, .node.target")) {
            element.classList.remove("source", "target");
        }
    };

    const endLink = () => {
        const { from, to } = linking;
        stopLink();
        if (to) {
            dotnet.invokeMethodAsync("LinkDrawn", from, to);
        }
    };

    // Draws the line to a circle (a loop, back to its own), or else to a point in the world.
    const aim = (name, point) => {
        if (linking.to !== name) {
            circles.get(linking.to)?.element.classList.remove("target");
            circles.get(name)?.element.classList.add("target");
            linking.to = name;
        }

        const start = circles.get(linking.from);
        if (name) {
            linking.line.setAttribute("d", route({ from: linking.from, to: name, lane: 0, lanes: 1 })?.d ?? "");
        } else if (start && point) {
            const reach = Math.hypot(point.x - start.x, point.y - start.y) || 1;
            linking.line.setAttribute("d", reach <= start.r ? "" : `M ${start.x + (point.x - start.x) / reach * start.r} ${start.y + (point.y - start.y) / reach * start.r} L ${point.x} ${point.y}`);
        }
    };

    // The circle under the pointer. The one the line leaves counts only once the pointer has been away from it.
    const follow = event => {
        const point = clientToWorld(root, view, event.clientX, event.clientY);
        const start = circles.get(linking.from);
        linking.away ||= !start || Math.hypot(point.x - start.x, point.y - start.y) > start.r + 24;
        let found = null;
        for (const [name, circle] of circles) {
            if ((name !== linking.from || linking.away) && Math.hypot(point.x - circle.x, point.y - circle.y) < circle.r + 12) {
                found = name;
            }
        }

        aim(found, point);
    };

    const isDouble = (what, event) => {
        const now = { what, at: event.timeStamp, x: event.clientX, y: event.clientY };
        const double = lastClick?.what === what && now.at - lastClick.at < 400 && Math.hypot(now.x - lastClick.x, now.y - lastClick.y) < 8;
        lastClick = double ? null : now;
        return double;
    };

    const onPointerDown = event => {
        // What is marked data-own is a plain button or field on the graph.
        if (event.button !== 0 || event.target.closest(".canvas-overlay, [data-own]")) {
            return;
        }

        stopGlide();
        if (linking) {
            // The second of two clicks: on a circle it links, elsewhere it stops.
            linking.away = true;
            follow(event);
            event.preventDefault();
            // The click that follows is the drawing's, and not the circle's under the pointer.
            root.setPointerCapture(event.pointerId);
            endLink();
            return;
        }

        const from = event.target.closest("[data-link-handle]");
        if (from) {
            if (!from.disabled) {
                startLink(from.dataset.linkHandle, { x: event.clientX, y: event.clientY, moved: false });
                root.setPointerCapture(event.pointerId);
                from.focus({ preventScroll: true, focusVisible: false });
            }

            event.preventDefault();
            return;
        }

        const node = event.target.closest("[data-node]");
        const link = event.target.closest("[data-chip], g[data-link]");
        const handle = event.target.closest("[data-box-handle]");
        const start = { startX: event.clientX, startY: event.clientY, moved: false, frame: 0 };
        if (node && circles.get(node.dataset.node)?.fixed) {
            gesture = { ...start, kind: "fixed", name: node.dataset.node };
        } else if (node) {
            gesture = { ...start, ...moving([node.dataset.node]), kind: "node", name: node.dataset.node };
        } else if (link) {
            gesture = { ...start, kind: "link", name: link.dataset.chip ?? link.dataset.link };
        } else if (handle) {
            const box = boxes.find(each => each.element.contains(handle));
            gesture = { ...start, ...moving(box?.members ?? []), kind: "box", name: box?.source };
        } else {
            gesture = { ...start, kind: "pan", x: view.x, y: view.y };
        }

        root.setPointerCapture(event.pointerId);
        event.preventDefault();
        (node ?? handle ?? link?.querySelector(".chip") ?? root).focus({ preventScroll: true, focusVisible: false });
    };

    const onPointerMove = event => {
        if (linking) {
            const drag = linking.dragged;
            if (drag && !drag.moved && Math.hypot(event.clientX - drag.x, event.clientY - drag.y) < 4) {
                return;
            }

            if (drag) {
                drag.moved = true;
            }

            follow(event);
            return;
        }

        if (!gesture) {
            return;
        }

        const dx = event.clientX - gesture.startX;
        const dy = event.clientY - gesture.startY;
        if (!gesture.moved && Math.hypot(dx, dy) < 4) {
            return;
        }

        gesture.moved = true;
        if (gesture.kind === "pan") {
            root.classList.add("panning");
            view = { ...view, x: gesture.x + dx, y: gesture.y + dy };
            apply();
        } else if (gesture.items) {
            const move = gesture;
            move.dx = dx / view.zoom;
            move.dy = dy / view.zoom;
            move.frame ||= requestAnimationFrame(() => {
                move.frame = 0;
                place(move);
            });
        }
    };

    const onPointerUp = event => {
        if (linking?.dragged) {
            if (root.hasPointerCapture(event.pointerId)) {
                root.releasePointerCapture(event.pointerId);
            }

            if (event.type === "pointercancel") {
                stopLink();
            } else if (linking.dragged.moved) {
                endLink();
            } else {
                // A click on the dot: the line now follows the pointer to the next click.
                linking.dragged = null;
            }

            return;
        }

        if (!gesture) {
            return;
        }

        const done = gesture;
        gesture = null;
        root.classList.remove("panning");
        cancelAnimationFrame(done.frame);
        if (root.hasPointerCapture(event.pointerId)) {
            root.releasePointerCapture(event.pointerId);
        }

        if (done.moved && done.kind === "pan") {
            notifyViewport();
        } else if (done.moved && done.items) {
            settle(done.kind, done.name, done);
        } else if (event.type === "pointercancel") {
            return;
        } else if (done.kind === "pan") {
            if (isDouble("", event)) {
                const at = clientToWorld(root, view, event.clientX, event.clientY);
                const box = root.getBoundingClientRect();
                dotnet.invokeMethodAsync("BackgroundDoubleClicked", at.x, at.y,
                    Math.max(8, Math.min(event.clientX - box.left, root.clientWidth - 292)), Math.max(8, Math.min(event.clientY - box.top, root.clientHeight - 260)));
            } else {
                dotnet.invokeMethodAsync("BackgroundClicked");
            }
        } else if (done.kind === "node" || done.kind === "fixed") {
            dotnet.invokeMethodAsync(isDouble(done.name, event) ? "NodeDoubleClicked" : "NodeClicked", done.name);
        } else if (done.kind === "link") {
            dotnet.invokeMethodAsync("LinkClicked", done.name);
        }
    };

    const zoomAt = (px, py, factor) => {
        stopGlide();
        view = zoomedAt(view, px, py, factor, graphMinZoom);
        apply();
        notifyViewport();
    };

    const onWheel = event => {
        if (event.target.closest(".canvas-overlay")) {
            return;
        }

        event.preventDefault();
        const box = root.getBoundingClientRect();
        zoomAt(event.clientX - box.left, event.clientY - box.top, Math.exp(-event.deltaY * 0.0015));
    };

    const arrows = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, -1], ArrowDown: [0, 1] };

    // While a link is drawn from the keyboard, the arrow keys go from circle to circle, Enter links and Escape or Tab stops.
    const onLinkKey = event => {
        if (arrows[event.key]) {
            event.preventDefault();
            dotnet.invokeMethodAsync("ArrowPressed", linking.to ?? linking.from, event.key);
        } else if (event.key === "Enter" || event.key === " ") {
            event.preventDefault();
            endLink();
        } else if (event.key === "Escape" || event.key === "Tab") {
            const from = world.querySelector(`[data-link-handle="${CSS.escape(linking.from)}"]`);
            stopLink();
            if (event.key === "Escape") {
                event.preventDefault();
                from?.focus({ preventScroll: true });
            }
        }
    };

    // Arrow keys walk the circles; with Shift they move the circle or the box that has the focus; on the canvas itself they pan.
    const onKeyDown = event => {
        if (event.target.closest(".canvas-overlay, input")) {
            return;
        }

        const dot = event.target.closest("[data-link-handle]");
        if (linking) {
            onLinkKey(event);
            return;
        }

        if (dot && (event.key === "Enter" || event.key === " ")) {
            // It starts as a loop; the arrow keys take it to another circle.
            event.preventDefault();
            startLink(dot.dataset.linkHandle, null);
            linking.away = true;
            aim(linking.from);
            return;
        }

        if (event.key === "F2" && event.target.closest("[data-node]")) {
            event.preventDefault();
            dotnet.invokeMethodAsync("NodeDoubleClicked", event.target.closest("[data-node]").dataset.node);
            return;
        }

        // On a proposal's buttons Delete does nothing: it isn't in the ontology, and what is selected isn't what has the focus.
        if (event.key === "Delete" && !event.target.closest(".proposal")) {
            event.preventDefault();
            dotnet.invokeMethodAsync("DeletePressed", event.target.closest("[data-node]")?.dataset.node ?? null, event.target.closest("[data-chip]")?.dataset.chip ?? null);
            return;
        }

        if (event.key === "Escape") {
            dotnet.invokeMethodAsync("EscapePressed");
            return;
        }

        const way = arrows[event.key];
        if (!way || event.ctrlKey || event.altKey || event.metaKey) {
            return;
        }

        event.preventDefault();
        const node = event.target.closest("[data-node]");
        const handle = event.target.closest("[data-box-handle]");
        if (event.shiftKey && (node || handle)) {
            const box = handle && boxes.find(each => each.element.contains(handle));
            const move = moving(node ? [node.dataset.node] : box?.members ?? []);
            move.dx = way[0] * grid;
            move.dy = way[1] * grid;
            settle(node ? "node" : "box", node ? node.dataset.node : box?.source, move);
        } else if (node) {
            dotnet.invokeMethodAsync("ArrowPressed", node.dataset.node, event.key);
        } else if (event.target === root) {
            goTo({ ...view, x: view.x - way[0] * 80, y: view.y - way[1] * 80 }, false);
        }
    };

    root.addEventListener("pointerdown", onPointerDown);
    root.addEventListener("pointermove", onPointerMove);
    root.addEventListener("pointerup", onPointerUp);
    root.addEventListener("pointercancel", onPointerUp);
    root.addEventListener("wheel", onWheel, { passive: false });
    root.addEventListener("keydown", onKeyDown);
    const resized = new ResizeObserver(show);
    resized.observe(root);
    apply();

    const bringIn = circle => {
        if (!circle) {
            return;
        }

        const x = circle.x * view.zoom + view.x;
        const y = circle.y * view.zoom + view.y;
        const reach = circle.r * view.zoom + 16;
        if (x < reach || y < reach || x > root.clientWidth - reach || y > root.clientHeight - reach) {
            goTo(centredOn(circle.x, circle.y));
        }
    };

    // A circle that was removed shrinks away. One that only got another name is where it was, so nothing leaves.
    const leave = before => {
        const gone = [...before].filter(([name, circle]) => !circles.has(name) && !circle.element.isConnected);
        const come = [...circles].filter(([name]) => !before.has(name)).map(([, circle]) => circle);
        if (calm.matches || gone.length > 6) {
            return;
        }

        for (const [, circle] of gone) {
            if (come.some(other => Math.hypot(other.x - circle.x, other.y - circle.y) < 1)) {
                continue;
            }

            const ghost = circle.element.cloneNode(true);
            ghost.removeAttribute("data-node");
            ghost.setAttribute("aria-hidden", "true");
            ghost.tabIndex = -1;
            ghost.classList.add("leaving");
            world.appendChild(ghost);
            setTimeout(() => ghost.remove(), 260);
        }
    };

    // The place of a circle, or of a link's chip.
    const placeOf = name => circles.get(name) ?? links.find(link => link.group.dataset.link === name)?.at;

    return {
        /** Reads the circles, arrows and boxes again and draws them; .NET calls it after each render. */
        refresh: () => {
            // A render during a drag keeps what the pointer holds: the gesture's own numbers are drawn over it.
            const before = circles;
            read();
            leave(before);
            if (linking) {
                if (circles.has(linking.from)) {
                    circles.get(linking.from).element.classList.add("source");
                    circles.get(linking.to)?.element.classList.add("target");
                } else {
                    stopLink();
                }
            }

            if (gesture?.items) {
                const again = moving(gesture.kind === "node" ? [gesture.name] : boxes.find(box => box.source === gesture.name)?.members ?? []);
                again.items.forEach((item, index) => {
                    item.x = gesture.items[index]?.x ?? item.x;
                    item.y = gesture.items[index]?.y ?? item.y;
                });
                Object.assign(gesture, { items: again.items, links: again.links, boxes: again.boxes });
                place(gesture);
            }

            links.forEach(draw);
            boxes.forEach(drawBox);
            apply();
            if (!drawn && circles.size > 0) {
                drawn = true;
                world.classList.add("first-draw");
                firstTimer = setTimeout(() => world.classList.remove("first-draw"), 900);
            }

            show();
        },
        /** Shows everything, with a margin, at most at 100%. */
        fit: () => fit(true),
        /** Zooms by a factor around the middle of the canvas. */
        zoomBy: factor => zoomAt(root.clientWidth / 2, root.clientHeight / 2, factor),
        /** Glides to a circle, or to a link's chip by the link's key. */
        flyTo: name => {
            const at = placeOf(name);
            if (at) {
                goTo(centredOn(at.x, at.y, Math.max(view.zoom, 0.8)));
            }
        },
        /** Glides to a place, keeping the zoom. */
        flyToPoint: (x, y) => goTo(centredOn(x, y)),
        /** Gives a circle the focus, moving the view only when it is out of sight. */
        focusNode: name => {
            const circle = circles.get(name);
            if (!circle) {
                return;
            }

            circle.element.focus({ preventScroll: true });
            if (linking) {
                aim(name);
            }

            bringIn(circle);
        },
        /** Brings a circle into view, when it is out of sight. */
        show: name => bringIn(circles.get(name)),
        /** Glides to some circles, with all of them in view. */
        frame: names => {
            const some = names.map(name => circles.get(name)).filter(circle => circle);
            if (some.length > 0) {
                goTo(fitted(root, some.map(circle => ({ left: circle.x - circle.r, top: circle.y - circle.r - 60, right: circle.x + circle.r, bottom: circle.y + circle.r })), graphMinZoom));
            }
        },
        /** Glides to a box, with all of it in view. */
        showBox: source => {
            const box = boxes.find(each => each.source === source);
            const at = box && extent(box);
            if (at) {
                goTo(fitted(root, [at], graphMinZoom));
            }
        },
        /** Shows the whole graph, when a circle that was just proposed is out of sight. */
        showGuesses: () => {
            if ([...circles.values()].some(circle => circle.fixed && !sees(circle))) {
                fit(true);
            }
        },
        /** Gives a field on the graph the focus, with its text selected. */
        select: field => {
            field?.focus({ preventScroll: true });
            field?.select?.();
        },
        /** The centre of the visible canvas, in world coordinates. */
        centre: () => clientToWorld(root, view, root.getBoundingClientRect().left + root.clientWidth / 2, root.getBoundingClientRect().top + root.clientHeight / 2),
        /** A point in the page in world coordinates. */
        toWorld: (clientX, clientY) => clientToWorld(root, view, clientX, clientY),
        /** Detaches every listener. */
        dispose: () => {
            clearTimeout(notifyTimer);
            clearTimeout(firstTimer);
            stopGlide();
            resized.disconnect();
            root.removeEventListener("pointerdown", onPointerDown);
            root.removeEventListener("pointermove", onPointerMove);
            root.removeEventListener("pointerup", onPointerUp);
            root.removeEventListener("pointercancel", onPointerUp);
            root.removeEventListener("wheel", onWheel);
            root.removeEventListener("keydown", onKeyDown);
        },
    };
}

/** Scrolls the ontology's text so that a line's number is in view; the page and the focus stay where they are. */
export function reveal(id) {
    const line = document.getElementById(id);
    const box = line?.closest(".onto-editor");
    if (box) {
        const calm = matchMedia("(prefers-reduced-motion: reduce)").matches;
        box.scrollTo({ top: line.offsetTop - box.clientHeight / 4, behavior: calm ? "auto" : "smooth" });
    }
}

// The arithmetic both canvases share: a view is { x, y, zoom }, the world's place and scale inside the canvas.

/** A point in the page, in world coordinates. */
function clientToWorld(root, view, clientX, clientY) {
    const box = root.getBoundingClientRect();
    return { x: (clientX - box.left - view.x) / view.zoom, y: (clientY - box.top - view.y) / view.zoom };
}

/** The view zoomed by a factor, within the limits, with the canvas point (px, py) staying where it is. */
function zoomedAt(view, px, py, factor, least = minZoom) {
    const zoom = Math.min(maxZoom, Math.max(least, view.zoom * factor));
    return { x: px - (px - view.x) * (zoom / view.zoom), y: py - (py - view.y) * (zoom / view.zoom), zoom };
}

/** The view that shows every box { left, top, right, bottom } in the middle, with a margin, at most at 100%. */
function fitted(root, boxes, least = minZoom) {
    if (boxes.length === 0) {
        return { x: 0, y: 0, zoom: 1 };
    }

    const left = Math.min(...boxes.map(box => box.left));
    const top = Math.min(...boxes.map(box => box.top));
    const right = Math.max(...boxes.map(box => box.right));
    const bottom = Math.max(...boxes.map(box => box.bottom));
    const margin = 48;
    const zoom = Math.min(1, Math.max(least,
        Math.min((root.clientWidth - 2 * margin) / (right - left), (root.clientHeight - 2 * margin) / (bottom - top))));
    return {
        x: (root.clientWidth - (right - left) * zoom) / 2 - left * zoom,
        y: (root.clientHeight - (bottom - top) * zoom) / 2 - top * zoom,
        zoom,
    };
}

function split(address) {
    const dot = address.indexOf(".");
    return [address.slice(0, dot), address.slice(dot + 1)];
}
