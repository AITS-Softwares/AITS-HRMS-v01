(function () {
    'use strict';
    const form = document.getElementById('usersFilterForm');
    const results = document.getElementById('usersResults');
    const page = document.querySelector('.users-page');
    if (!form || !results || !page) return;
    const error = document.getElementById('usersFilterError');
    let timer, pending, revision = 0;

    async function update(version) {
        const url = new URL(form.action, location.href);
        url.search = new URLSearchParams(new FormData(form)).toString();
        const request = new AbortController();
        pending = request;
        const timeout = setTimeout(() => request.abort(), 15000);
        results.setAttribute('aria-busy', 'true');
        error.hidden = true;
        try {
            const response = await fetch(url, { signal: request.signal, cache: 'no-store' });
            if (!response.ok || response.redirected) throw new Error('Unable to load users');
            const documentResult = new DOMParser().parseFromString(await response.text(), 'text/html');
            const next = documentResult.getElementById('usersResults');
            const stats = documentResult.querySelector('.users-page .stats-row');
            const count = documentResult.querySelector('.users-page .badge-count');
            if (!next || !stats || !count || documentResult.querySelector('.users-page .alert-danger'))
                throw new Error('Incomplete user results');
            if (version !== revision) return;
            const scrollLeft = results.querySelector('.users-table-wrap')?.scrollLeft || 0;
            results.innerHTML = next.innerHTML;
            results.dataset.resultCount = next.dataset.resultCount;
            results.querySelector('.users-table-wrap').scrollLeft = scrollLeft;
            page.querySelector('.stats-row').replaceWith(stats);
            page.querySelector('.badge-count').textContent = count.textContent;
            history.replaceState(null, '', url);
        } catch (_) {
            if (version === revision) error.hidden = false;
        } finally {
            clearTimeout(timeout);
            if (version === revision) results.setAttribute('aria-busy', 'false');
        }
    }

    function schedule(delay) {
        clearTimeout(timer);
        pending?.abort();
        const version = ++revision;
        timer = setTimeout(() => update(version), delay);
    }
    form.addEventListener('submit', event => { event.preventDefault(); schedule(0); });
    form.addEventListener('input', event => {
        if (event.target.tagName === 'INPUT' && !event.isComposing) schedule(250);
    });
    form.addEventListener('compositionend', () => schedule(250));
    form.addEventListener('change', event => { if (event.target.tagName === 'SELECT') schedule(0); });
    document.getElementById('usersFilterReset').addEventListener('click', event => {
        if (event.ctrlKey || event.metaKey || event.shiftKey || event.altKey || event.button > 0) return;
        event.preventDefault();
        for (const control of form.querySelectorAll('input[name], select[name]')) control.value = '';
        schedule(0);
    });
}());
