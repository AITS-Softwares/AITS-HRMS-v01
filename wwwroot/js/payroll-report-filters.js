(function () {
    'use strict';
    const form = document.getElementById('salaryReportFilters');
    const results = document.getElementById('salaryReportResults');
    const warning = document.getElementById('salaryReportFilterError');
    if (!form || !results || !warning) return;
    let timer, pending, revision = 0;
    async function update(version) {
        const from = form.elements.namedItem('fromDate');
        const to = form.elements.namedItem('toDate');
        if (!form.checkValidity() || !from.value || !to.value || from.value > to.value) {
            warning.hidden = false;
            warning.textContent = 'Choose a valid date range.';
            return;
        }
        const url = new URL(location.pathname, location.origin);
        url.search = new URLSearchParams(new FormData(form)).toString();
        const request = new AbortController(); pending = request;
        const timeout = setTimeout(() => request.abort(), 30000);
        results.setAttribute('aria-busy', 'true'); warning.hidden = true;
        try {
            const response = await fetch(url, { signal: request.signal, cache: 'no-store' });
            if (!response.ok || response.redirected) throw new Error('Report unavailable');
            const next = new DOMParser().parseFromString(await response.text(), 'text/html').getElementById('salaryReportResults');
            if (!next || next.dataset.loadFailed === 'true') throw new Error('Report unavailable');
            if (version !== revision) return;
            results.innerHTML = next.innerHTML; results.dataset.loadFailed = 'false';
            history.replaceState(null, '', url);
        } catch (_) {
            if (version === revision) {
                warning.hidden = false;
                warning.textContent = 'The report could not be updated. Check the filters and try again.';
            }
        } finally {
            clearTimeout(timeout);
            if (version === revision) results.setAttribute('aria-busy', 'false');
        }
    }
    function schedule(delay) {
        clearTimeout(timer); pending?.abort(); results.setAttribute('aria-busy', 'false');
        const version = ++revision;
        timer = setTimeout(() => update(version), delay);
    }
    form.addEventListener('input', event => { if (!event.isComposing) schedule(400); });
    form.addEventListener('compositionend', () => schedule(400));
    form.addEventListener('change', event => { if (event.target.tagName === 'SELECT' || event.target.type === 'date') schedule(0); });
    form.addEventListener('submit', event => { event.preventDefault(); schedule(0); });
}());
