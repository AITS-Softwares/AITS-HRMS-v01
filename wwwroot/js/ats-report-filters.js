(function () {
    'use strict';
    const form = document.getElementById('atsReportFilters'), results = document.getElementById('atsReportResults');
    if (!form || !results) return;
    const error = document.getElementById('atsReportFilterError');
    let timer, pending, revision = 0;
    async function update(version) {
        if (!form.checkValidity()) {
            error.textContent = 'Enter a minimum ATS score between 0 and 100.'; error.hidden = false; return;
        }
        const url = new URL(form.action, location.href);
        url.search = new URLSearchParams(new FormData(form)).toString();
        const request = new AbortController(); pending = request;
        const timeout = setTimeout(() => request.abort(), 30000);
        results.setAttribute('aria-busy', 'true'); error.hidden = true;
        try {
            const response = await fetch(url, { signal: request.signal, cache: 'no-store' });
            if (!response.ok || response.redirected) throw new Error('Report unavailable');
            const doc = new DOMParser().parseFromString(await response.text(), 'text/html');
            const next = doc.getElementById('atsReportResults');
            if (!next || next.dataset.loadFailed === 'true') throw new Error('Report unavailable');
            if (version !== revision) return;
            results.innerHTML = next.innerHTML; results.dataset.loadFailed = 'false';
            const statuses = doc.getElementById('ats-report-statuses');
            if (statuses) document.getElementById('ats-report-statuses').replaceChildren(...statuses.childNodes);
            history.replaceState(null, '', url);
        } catch (_) {
            if (version === revision) { error.textContent = 'The report could not be updated. Please try again.'; error.hidden = false; }
        } finally {
            clearTimeout(timeout);
            if (version === revision) results.setAttribute('aria-busy', 'false');
        }
    }
    function schedule(delay) {
        clearTimeout(timer); pending?.abort(); results.setAttribute('aria-busy', 'false');
        const version = ++revision; timer = setTimeout(() => update(version), delay);
    }
    form.addEventListener('input', event => { if (!event.isComposing) schedule(350); });
    form.addEventListener('compositionend', () => schedule(350));
    form.addEventListener('submit', event => { event.preventDefault(); schedule(0); });
    document.getElementById('atsReportReset').addEventListener('click', event => {
        if (event.ctrlKey || event.metaKey || event.shiftKey || event.altKey || event.button > 0) return;
        event.preventDefault(); form.querySelectorAll('input[name]').forEach(input => { input.value = ''; }); schedule(0);
    });
}());
