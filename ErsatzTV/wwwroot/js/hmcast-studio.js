// HMCast 3.0 — Screen Layout Studio Interaction Script
// Suporte a arrasto fluido a 60 fps com pointer events e aceleração por hardware (translate3d)
// O servidor Blazor é invocado EXCLUSIVAMENTE no pointerup, garantindo zero tráfego durante o movimento.

window.HMCastStudio = (function () {
    let instances = {};

    function init(containerId, dotNetHelper) {
        if (instances[containerId]) {
            dispose(containerId);
        }

        const container = document.getElementById(containerId);
        if (!container) return;

        let isDragging = false;
        let activeElement = null;
        let pointerId = null;
        let hasMoved = false;
        let startX = 0;
        let startY = 0;
        let currentDx = 0;
        let currentDy = 0;
        let containerWidth = 0;
        let containerHeight = 0;
        let initialNormX = 0;
        let initialNormY = 0;
        let elementIndex = -1;

        function onPointerDown(e) {
            if (e.button !== 0) return;

            const draggable = e.target.closest('.studio-draggable');
            if (!draggable || !container.contains(draggable)) return;

            // Não inicia arraste se clicou em controles de formulário ou botões internos
            if (e.target.closest('button, input, select, textarea, a, .no-drag')) return;

            isDragging = true;
            activeElement = draggable;
            pointerId = e.pointerId;
            hasMoved = false;
            startX = e.clientX;
            startY = e.clientY;
            currentDx = 0;
            currentDy = 0;

            const rect = container.getBoundingClientRect();
            containerWidth = rect.width;
            containerHeight = rect.height;

            initialNormX = parseFloat(draggable.getAttribute('data-x')) || 0;
            initialNormY = parseFloat(draggable.getAttribute('data-y')) || 0;
            elementIndex = parseInt(draggable.getAttribute('data-index'), 10);

            try {
                draggable.setPointerCapture(pointerId);
            } catch (_) {}

            draggable.classList.add('studio-dragging');
            e.preventDefault();
        }

        function onPointerMove(e) {
            if (!isDragging || e.pointerId !== pointerId || !activeElement) return;

            currentDx = e.clientX - startX;
            currentDy = e.clientY - startY;

            if (Math.abs(currentDx) > 3 || Math.abs(currentDy) > 3) {
                hasMoved = true;
            }

            const startPixelX = initialNormX * containerWidth;
            const startPixelY = initialNormY * containerHeight;

            let targetPixelX = startPixelX + currentDx;
            let targetPixelY = startPixelY + currentDy;

            // Limitar dentro dos limites do container (0 a containerWidth e 0 a containerHeight)
            targetPixelX = Math.max(0, Math.min(containerWidth, targetPixelX));
            targetPixelY = Math.max(0, Math.min(containerHeight, targetPixelY));

            const appliedDx = targetPixelX - startPixelX;
            const appliedDy = targetPixelY - startPixelY;

            // 60 fps puro com GPU translate3d — NENHUMA CHAMADA AO SERVIDOR BLAZOR AQUI
            activeElement.style.transform = 'translate3d(' + appliedDx + 'px, ' + appliedDy + 'px, 0px)';
            activeElement.style.willChange = 'transform';
        }

        function onPointerUp(e) {
            if (!isDragging || e.pointerId !== pointerId || !activeElement) return;

            try {
                activeElement.releasePointerCapture(pointerId);
            } catch (_) {}

            activeElement.classList.remove('studio-dragging');
            activeElement.style.transform = '';
            activeElement.style.willChange = '';

            if (hasMoved && containerWidth > 0 && containerHeight > 0) {
                const startPixelX = initialNormX * containerWidth;
                const startPixelY = initialNormY * containerHeight;

                let finalPixelX = startPixelX + currentDx;
                let finalPixelY = startPixelY + currentDy;

                finalPixelX = Math.max(0, Math.min(containerWidth, finalPixelX));
                finalPixelY = Math.max(0, Math.min(containerHeight, finalPixelY));

                const normX = Math.max(0.0, Math.min(1.0, finalPixelX / containerWidth));
                const normY = Math.max(0.0, Math.min(1.0, finalPixelY / containerHeight));

                const roundedX = Math.round(normX * 10000) / 10000;
                const roundedY = Math.round(normY * 10000) / 10000;

                // Envia ao C# apenas ao soltar o elemento (pointerup)
                if (dotNetHelper) {
                    dotNetHelper.invokeMethodAsync('OnElementDragEnd', elementIndex, roundedX, roundedY);
                }
            } else {
                // Clique simples sem arraste — seleciona o elemento
                if (dotNetHelper) {
                    dotNetHelper.invokeMethodAsync('OnElementSelected', elementIndex);
                }
            }

            isDragging = false;
            activeElement = null;
            pointerId = null;
            hasMoved = false;
        }

        function onPointerCancel(e) {
            if (!isDragging || e.pointerId !== pointerId || !activeElement) return;

            try {
                activeElement.releasePointerCapture(pointerId);
            } catch (_) {}

            activeElement.classList.remove('studio-dragging');
            activeElement.style.transform = '';
            activeElement.style.willChange = '';

            isDragging = false;
            activeElement = null;
            pointerId = null;
            hasMoved = false;
        }

        container.addEventListener('pointerdown', onPointerDown);
        window.addEventListener('pointermove', onPointerMove, { passive: true });
        window.addEventListener('pointerup', onPointerUp);
        window.addEventListener('pointercancel', onPointerCancel);

        instances[containerId] = {
            container: container,
            destroy: function () {
                container.removeEventListener('pointerdown', onPointerDown);
                window.removeEventListener('pointermove', onPointerMove);
                window.removeEventListener('pointerup', onPointerUp);
                window.removeEventListener('pointercancel', onPointerCancel);
            }
        };
    }

    function dispose(containerId) {
        if (instances[containerId]) {
            try {
                instances[containerId].destroy();
            } catch (_) {}
            delete instances[containerId];
        }
    }

    return {
        init: init,
        dispose: dispose
    };
})();
