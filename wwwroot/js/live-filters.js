(function () {
    'use strict';
    const focusKey = 'hrms-live-filter-focus';
    const forms = Array.from(document.querySelectorAll('.main-content form')).filter(form =>
        form.getAttribute('method')?.toLowerCase() === 'get' && form.dataset.liveFilter !== 'off'
        && !form.target && new URL(form.action || location.href, location.href).origin === location.origin
        && form.querySelector('input[name]:not([type="hidden"]), select[name]'));

    function urlFor(form) {
        const url = new URL(form.action || location.href, location.href);
        url.search = new URLSearchParams(new FormData(form)).toString();
        return url;
    }
    forms.forEach(function (form, index) {
        let timer, pending, revision = 0, failed = false;
        const results = form.dataset.results ? document.querySelector(form.dataset.results) : null;
        const status = form.querySelector('.live-filter-status');
        const say = text => { if (status) status.textContent = text; };
        form.classList.add('live-filter-enabled');
        // GET forms are filters; POST save/create/action forms are never touched.
        form.querySelectorAll('button').forEach(button => {
            if ((button.type === 'submit' || !button.type) && /^(apply|search|filter)$/i.test(button.textContent.trim()))
                button.setAttribute('data-filter-fallback', '');
        });

        async function search(control, version) {
            const url = urlFor(form);
            if (!results) {
                if (url.href === location.href) return;
                try {
                    sessionStorage.setItem(focusKey, JSON.stringify({ path: url.pathname, form: index,
                        name: control?.name, start: control?.selectionStart, end: control?.selectionEnd }));
                } catch (_) { /* Filtering also works when browser storage is disabled. */ }
                location.replace(url.href);
                return;
            }
            pending = new AbortController();
            const request = pending;
            const timeout = setTimeout(() => request.abort(), 15000);
            results.setAttribute('aria-busy', 'true');
            say('Searching…');
            try {
                const response = await fetch(url.href, { headers: { 'X-Live-Filter': 'employee' },
                    signal: request.signal, cache: 'no-store' });
                if (!response.ok || response.redirected || response.headers.get('X-Employee-Results') !== 'true')
                    throw new Error('Search failed. Use Apply to retry.');
                const html = await response.text();
                if (version !== revision) return;
                results.innerHTML = html;
                history.replaceState(null, '', url.href);
                const count = results.querySelector('[data-result-count]')?.dataset.resultCount;
                say(count === undefined ? '' : count + ' employee' + (count === '1' ? '' : 's'));
            } catch (error) {
                if (version !== revision) return;
                failed = true;
                form.classList.remove('live-filter-enabled');
                say(error.name === 'AbortError' ? 'Search timed out. Use Apply to retry.' : 'Search failed. Use Apply to retry.');
            } finally {
                clearTimeout(timeout);
                if (version === revision) results.setAttribute('aria-busy', 'false');
            }
        }
        function schedule(control, delay) {
            clearTimeout(timer);
            pending?.abort();
            const version = ++revision;
            failed = false;
            form.classList.add('live-filter-enabled');
            timer = setTimeout(() => search(control, version), delay);
        }
        form.addEventListener('input', function (event) {
            if (event.isComposing || !event.target.name || event.target.tagName !== 'INPUT') return;
            if (!['text', 'search', 'email', 'tel', 'number'].includes(event.target.type)) return;
            schedule(event.target, 300);
        });
        form.addEventListener('compositionend', event => { if (event.target.name) schedule(event.target, 300); });
        form.addEventListener('change', event => { if (event.target.name) schedule(event.target, 0); });
        form.addEventListener('submit', function (event) {
            clearTimeout(timer);
            if (!results || failed) return;
            event.preventDefault();
            schedule(document.activeElement, 0);
        });

        if (results) {
            document.querySelectorAll('.employee-status-tab, .employee-sort-button').forEach(link => {
                link.addEventListener('click', function (event) {
                    if (event.ctrlKey || event.metaKey || event.shiftKey || event.altKey || event.button > 0) return;
                    event.preventDefault();
                    const target = new URL(link.href, location.href);
                    const field = link.classList.contains('employee-status-tab') ? 'status' : 'sort';
                    const input = form.elements.namedItem(field);
                    if (input) input.value = target.searchParams.get(field) ?? '';
                    document.querySelectorAll(field === 'status' ? '.employee-status-tab' : '.employee-sort-button')
                        .forEach(item => item.classList.toggle('active', new URL(item.href, location.href).searchParams.get(field) === input?.value));
                    schedule(input, 0);
                });
            });
        }
    });

    try {
        const saved = JSON.parse(sessionStorage.getItem(focusKey) || 'null');
        sessionStorage.removeItem(focusKey);
        if (saved?.path === location.pathname) {
            const field = forms[saved.form]?.elements.namedItem(saved.name);
            field?.focus({ preventScroll: true });
            if (field?.setSelectionRange && saved.start != null) field.setSelectionRange(saved.start, saved.end);
        }
    } catch (_) { /* Focus restoration must not prevent page filtering. */ }
}());
