(function () {
    'use strict';
    const form = document.getElementById('salarySlipFilterForm');
    const results = document.getElementById('salarySlipResults');
    const error = document.getElementById('salarySlipFilterError');
    if (!form || !results || !error) return;
    let pending, timer, revision = 0;
    async function search(version) {
        const url = new URL(form.action, location.href);
        url.search = new URLSearchParams(new FormData(form)).toString();
        const request = new AbortController();
        pending = request;
        const timeout = setTimeout(() => request.abort(), 20000);
        results.setAttribute('aria-busy', 'true');
        error.hidden = true;
        try {
            const response = await fetch(url, { signal: request.signal, cache: 'no-store' });
            if (!response.ok || response.redirected) throw new Error('Search unavailable');
            const next = new DOMParser().parseFromString(await response.text(), 'text/html').getElementById('salarySlipResults');
            if (!next || next.dataset.loadFailed === 'true') throw new Error('Search unavailable');
            if (version !== revision) return;
            results.innerHTML = next.innerHTML;
            results.dataset.loadFailed = 'false';
            history.replaceState(null, '', url);
        } catch (_) {
            if (version === revision) error.hidden = false;
        } finally {
            clearTimeout(timeout);
            if (version === revision) results.setAttribute('aria-busy', 'false');
        }
    }
    function schedule(delay) {
        clearTimeout(timer); pending?.abort();
        const version = ++revision;
        timer = setTimeout(() => search(version), delay);
    }
    form.addEventListener('input', event => { if (!event.isComposing) schedule(350); });
    form.addEventListener('compositionend', () => schedule(350));
    form.addEventListener('submit', event => { event.preventDefault(); schedule(0); });
    document.getElementById('salarySlipFilterReset').addEventListener('click', event => {
        if (event.ctrlKey || event.metaKey || event.shiftKey || event.altKey || event.button > 0) return;
        event.preventDefault();
        form.querySelectorAll('input[name]').forEach(input => { input.value = ''; });
        schedule(0);
    });
    results.addEventListener('click', event => {
        const refresh = event.target.closest('.salary-slips__refresh');
        if (!refresh || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey || event.button > 0) return;
        event.preventDefault(); schedule(0);
    });
}());
