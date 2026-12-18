// NeuRail's workflow canvas (DEC-004). Blazor renders the cards, the ports and one <g> per link; this module owns
// everything that follows the pointer, so a drag never re-renders Blazor: panning and zooming the world, moving a card
// until it is dropped, the line that follows the pointer while linking, and the link curves, which depend on where the
// cards' ports are laid out. It reports only finished gestures to .NET.

const minZoom = 0.25;
const maxZoom = 2;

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
    const toWorld = (clientX, clientY) => {
        const box = root.getBoundingClientRect();
        return { x: (clientX - box.left - view.x) / view.zoom, y: (clientY - box.top - view.y) / view.zoom };
    };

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
        if (event.target.closest("textarea, .canvas-overlay, .mud-popover")) {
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
            && !event.target.closest("input, textarea, select, [contenteditable='true'], .mud-popover")) {
            event.preventDefault();
            dotnet.invokeMethodAsync("DeletePressed");
        }
    };

    const zoomAt = (px, py, factor) => {
        const zoom = Math.min(maxZoom, Math.max(minZoom, view.zoom * factor));
        view.x = px - (px - view.x) * (zoom / view.zoom);
        view.y = py - (py - view.y) * (zoom / view.zoom);
        view.zoom = zoom;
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
            if (cards.length === 0) {
                view = { x: 0, y: 0, zoom: 1 };
            } else {
                const left = Math.min(...cards.map(card => card.offsetLeft));
                const top = Math.min(...cards.map(card => card.offsetTop));
                const right = Math.max(...cards.map(card => card.offsetLeft + card.offsetWidth));
                const bottom = Math.max(...cards.map(card => card.offsetTop + card.offsetHeight));
                const margin = 48;
                const zoom = Math.min(1, Math.max(minZoom,
                    Math.min((root.clientWidth - 2 * margin) / (right - left), (root.clientHeight - 2 * margin) / (bottom - top))));
                view = {
                    x: (root.clientWidth - (right - left) * zoom) / 2 - left * zoom,
                    y: (root.clientHeight - (bottom - top) * zoom) / 2 - top * zoom,
                    zoom,
                };
            }

            apply();
            notifyViewport();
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

function split(address) {
    const dot = address.indexOf(".");
    return [address.slice(0, dot), address.slice(dot + 1)];
}
