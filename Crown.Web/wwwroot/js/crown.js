// Подтверждение опасных действий: <button data-confirm="Текст?">.
document.addEventListener('click', function (e) {
    var el = e.target.closest('[data-confirm]');
    if (el && !window.confirm(el.getAttribute('data-confirm'))) {
        e.preventDefault();
    }
});

// Клик по строке/карточке → data-href (как table-row-action в Ratchet).
document.addEventListener('click', function (e) {
    if (e.target.closest('a, button, input, label, select, textarea, .table-row-actions')) {
        return;
    }
    var row = e.target.closest('.table-row-action[data-href]');
    if (!row) {
        return;
    }
    var href = row.getAttribute('data-href');
    if (href) {
        window.location.href = href;
    }
});

document.addEventListener('keydown', function (e) {
    if (e.key !== 'Enter' && e.key !== ' ') {
        return;
    }
    var row = e.target.closest('.table-row-action[data-href]');
    if (!row || e.target !== row) {
        return;
    }
    e.preventDefault();
    var href = row.getAttribute('data-href');
    if (href) {
        window.location.href = href;
    }
});

// Infinite scroll списков (как ratchetInfiniteScroll): догрузка кусков при появлении sentinel.
(function () {
    var mqMobile = window.matchMedia('(max-width: 640px)');

    function bind(host) {
        if (host.dataset.infiniteBound === '1') {
            return;
        }

        var moreUrl = host.getAttribute('data-more-url');
        if (!moreUrl) {
            return;
        }

        var skip = parseInt(host.getAttribute('data-skip') || '0', 10) || 0;
        var loading = false;
        var isCards = host.classList.contains('schedule-mobile-cards');
        var wrap = host.closest('.crown-table-wrap') || host;
        var sentinel = document.querySelector('.infinite-scroll-sentinel');
        var observer = null;
        if (!sentinel) {
            sentinel = document.createElement('div');
            sentinel.className = 'infinite-scroll-sentinel';
            if (wrap.parentNode) {
                wrap.parentNode.insertBefore(sentinel, wrap.nextSibling);
            } else {
                return;
            }
        }

        function isActive() {
            // На мобиле крутим карточки, на десктопе — tbody; sentinel общий.
            return isCards ? mqMobile.matches : !mqMobile.matches;
        }

        function readHasMore() {
            return host.getAttribute('data-has-more') === 'true';
        }

        // Таблица и карточки — один список: общий флаг, иначе спиннер зависает на парном host.
        function publishHasMore(value) {
            document.querySelectorAll('[data-infinite-scroll]').forEach(function (el) {
                el.setAttribute('data-has-more', value ? 'true' : 'false');
            });
        }

        function setSentinel() {
            if (!isActive()) {
                return;
            }

            if (readHasMore()) {
                sentinel.hidden = false;
                sentinel.innerHTML = loading
                    ? '<span class="spinner-border spinner-border-sm" role="status" aria-hidden="true"></span><span class="ms-2">Загрузка…</span>'
                    : '';
            } else {
                sentinel.hidden = true;
                sentinel.innerHTML = '';
                if (observer) {
                    observer.disconnect();
                    observer = null;
                }
            }
        }

        async function loadMore() {
            if (!isActive() || !readHasMore() || loading) {
                return;
            }

            loading = true;
            setSentinel();
            var prevSkip = skip;
            try {
                var url = new URL(moreUrl, window.location.origin);
                url.searchParams.set('skip', String(skip));
                var res = await fetch(url.toString(), {
                    credentials: 'same-origin',
                    headers: { 'Accept': 'text/html' }
                });
                if (!res.ok) {
                    publishHasMore(false);
                    return;
                }

                var html = await res.text();
                var more = (res.headers.get('X-Has-More') || '').toLowerCase() === 'true';
                if (html && html.trim()) {
                    if (isCards) {
                        var empty = host.querySelector('p.text-muted');
                        if (empty) {
                            empty.remove();
                        }
                        host.insertAdjacentHTML('beforeend', html);
                        skip = host.querySelectorAll('.schedule-card').length;
                    } else {
                        var emptyRow = host.querySelector('.crown-empty-row');
                        if (emptyRow) {
                            emptyRow.remove();
                        }
                        host.insertAdjacentHTML('beforeend', html);
                        skip = host.querySelectorAll('tr:not(.crown-empty-row)').length;
                    }
                    host.setAttribute('data-skip', String(skip));
                    // skip не вырос — ответ пустой/дубль, стоп (иначе вечный спиннер).
                    if (skip <= prevSkip) {
                        more = false;
                    }
                    // Мягкий потолок DOM — дальше только со сбросом фильтра.
                    if (skip >= 2000) {
                        more = false;
                    }
                    publishHasMore(more);
                } else {
                    publishHasMore(false);
                }
            } catch (err) {
                console.warn('infinite scroll', err);
                publishHasMore(false);
            } finally {
                loading = false;
                setSentinel();
            }
        }

        host.dataset.infiniteBound = '1';
        setSentinel();
        if (!readHasMore()) {
            return;
        }

        function ensureObserver() {
            if (observer || !readHasMore()) {
                return;
            }
            observer = new IntersectionObserver(function (entries) {
                for (var i = 0; i < entries.length; i++) {
                    if (entries[i].isIntersecting) {
                        loadMore();
                    }
                }
            }, { rootMargin: '300px' });
            observer.observe(sentinel);
        }

        ensureObserver();

        mqMobile.addEventListener('change', function () {
            setSentinel();
            if (isActive()) {
                ensureObserver();
            }
        });
    }

    function initAll() {
        document.querySelectorAll('[data-infinite-scroll]').forEach(bind);
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', initAll);
    } else {
        initAll();
    }
})();

// Лимит вложения: не отправляем файл больше настройки и показываем ошибку у поля.
(function () {
    function limitError(input, message) {
        var box = input.parentElement && input.parentElement.querySelector('.file-limit-error');
        if (!box) {
            box = document.createElement('div');
            box.className = 'file-limit-error alert alert-danger mt-2 mb-0';
            input.insertAdjacentElement('afterend', box);
        }
        box.textContent = message;
        box.hidden = !message;
    }

    function oversized(input) {
        var maxBytes = Number(input.getAttribute('data-max-bytes') || '0');
        var maxMb = input.getAttribute('data-max-mb') || '';
        if (!maxBytes || !input.files) {
            return null;
        }
        for (var i = 0; i < input.files.length; i++) {
            if (input.files[i].size > maxBytes) {
                return 'Файл «' + input.files[i].name + '» слишком большой (макс. ' + maxMb + ' МБ).';
            }
        }
        return null;
    }

    document.addEventListener('change', function (e) {
        var input = e.target;
        if (!input || input.type !== 'file' || !input.hasAttribute('data-max-bytes')) {
            return;
        }
        var message = oversized(input);
        if (message) {
            input.value = '';
            limitError(input, message);
        } else {
            limitError(input, '');
        }
    });

    document.addEventListener('submit', function (e) {
        var form = e.target;
        if (!form || !form.querySelectorAll) {
            return;
        }
        var inputs = form.querySelectorAll('input[type=file][data-max-bytes]');
        for (var i = 0; i < inputs.length; i++) {
            var message = oversized(inputs[i]);
            if (message) {
                e.preventDefault();
                limitError(inputs[i], message);
                return;
            }
        }
    });
})();

// Фильтры (GET): select/checkbox — сразу submit. POST-формы с list-filters не трогаем.
document.addEventListener('change', function (e) {
    var el = e.target;
    if (!el || (el.tagName !== 'SELECT' && el.type !== 'checkbox')) {
        return;
    }
    var form = el.closest('form.list-filters');
    if (!form) {
        return;
    }
    var method = (form.getAttribute('method') || 'get').toLowerCase();
    if (method !== 'get') {
        return;
    }
    form.requestSubmit();
});

// Первая буква свободного текста — заглавная при отправке формы. Логины, пароли, почта,
// коды, телефоны, поиск, имена файлов/папок и подтверждения не трогаем.
(function () {
    var skipName = /password|username|login|email|code|phone|search|^q$|token|file|folder|key|host|url|confirm|vin|plate|(^|\.)(user|from)$/i;
    var skipType = /^(password|email|tel|url|search|number|date|datetime-local|time|month|week|hidden|file|checkbox|radio|color|range)$/;

    function capitalize(el) {
        var v = el.value;
        var m = /^\s*(\S)/.exec(v);
        if (!m) {
            return;
        }
        var ch = m[1];
        var up = ch.toLocaleUpperCase('ru-RU');
        if (ch !== up) {
            var i = m[0].length - 1;
            el.value = v.slice(0, i) + up + v.slice(i + 1);
        }
    }

    document.addEventListener('submit', function (e) {
        var form = e.target;
        if (!form || !form.querySelectorAll || (form.getAttribute('method') || 'get').toLowerCase() === 'get') {
            return;
        }
        form.querySelectorAll('input, textarea').forEach(function (el) {
            var type = (el.getAttribute('type') || 'text').toLowerCase();
            if (el.tagName === 'INPUT' && skipType.test(type)) {
                return;
            }
            if (el.readOnly || el.disabled) {
                return;
            }
            if (skipName.test(el.name || '') || skipName.test(el.id || '')) {
                return;
            }
            capitalize(el);
        });
    }, true);
})();
