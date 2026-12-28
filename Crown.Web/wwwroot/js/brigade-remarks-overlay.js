// Оверлей нарушений в списках рейтинга: клик по бейджу, «Устранено» без рамки формы.
(() => {
    window.CrownBrigadeRemarks = {
        mount(opts) {
            const overlay = document.getElementById('brigadeRemarksOverlay');
            const list = document.getElementById('brigadeRemarksList');
            const meta = document.getElementById('brigadeRemarksMeta');
            const err = document.getElementById('brigadeRemarksError');
            const antiforgery = document.querySelector('input[name="__RequestVerificationToken"]')?.value || '';
            if (!overlay || !list || !meta || !err || !opts) return;

            function openOverlay() {
                overlay.classList.remove('d-none');
                overlay.hidden = false;
            }
            function closeOverlay() {
                overlay.classList.add('d-none');
                overlay.hidden = true;
            }

            document.getElementById('brigadeRemarksClose')?.addEventListener('click', closeOverlay);
            overlay.addEventListener('click', (e) => { if (e.target === overlay) closeOverlay(); });

            document.addEventListener('click', (e) => {
                const btn = e.target.closest('.brigade-remarks-open');
                if (!btn) return;
                e.preventDefault();
                e.stopPropagation();
                const id = btn.getAttribute(opts.idAttr || 'data-record-id');
                if (id) openRemarks(id);
            });

            async function openRemarks(id) {
                list.innerHTML = '<p class="text-muted">Загрузка…</p>';
                err.classList.add('d-none');
                meta.textContent = '';
                openOverlay();
                try {
                    const res = await fetch(opts.loadUrl(id));
                    if (!res.ok) throw new Error('load_failed');
                    const data = await res.json();
                    meta.textContent = opts.meta ? opts.meta(data) : '';
                    const items = opts.items ? opts.items(data) : (data.remarks || []);
                    if (!items.length) {
                        list.innerHTML = '<p class="text-muted">Нарушений нет.</p>';
                        return;
                    }
                    list.innerHTML = '';
                    items.forEach((r, i) => {
                        const row = document.createElement('div');
                        row.className = 'brigade-remark-row';
                        const text = document.createElement('div');
                        text.className = 'brigade-remark-text';
                        const comment = r.comment && !r.isManual ? ` (${r.comment})` : '';
                        text.textContent = `${i + 1}. ${r.text || ''}${comment}`;
                        row.appendChild(text);
                        const canToggle = opts.canEnter && opts.resolveUrl && r.id && r.isResolved !== undefined && r.isResolved !== null;
                        if (canToggle) {
                            const form = document.createElement('form');
                            form.method = 'post';
                            form.className = 'crown-op-form';
                            form.action = opts.resolveUrl(r.id, !r.isResolved);
                            const token = document.createElement('input');
                            token.type = 'hidden';
                            token.name = '__RequestVerificationToken';
                            token.value = antiforgery;
                            form.appendChild(token);
                            const toggle = document.createElement('button');
                            toggle.type = 'submit';
                            toggle.className = r.isResolved ? 'btn btn-sm btn-outline-success' : 'btn btn-sm btn-outline-warning';
                            toggle.textContent = r.isResolved ? 'Устранено' : 'Не устранено';
                            form.appendChild(toggle);
                            row.appendChild(form);
                        } else if (r.isResolved !== undefined && r.isResolved !== null) {
                            const badge = document.createElement('span');
                            badge.className = r.isResolved ? 'badge bg-success' : 'badge bg-warning text-dark';
                            badge.textContent = r.isResolved ? 'Устранено' : 'Не устранено';
                            row.appendChild(badge);
                        }
                        list.appendChild(row);
                    });
                } catch {
                    list.innerHTML = '';
                    err.textContent = 'Не удалось загрузить нарушения.';
                    err.classList.remove('d-none');
                }
            }
        }
    };
})();
