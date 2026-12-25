(function () {
    'use strict';
    document.querySelectorAll('[data-ats-list]').forEach(page => {
        const form = page.querySelector('form');
        const rows = [...page.querySelectorAll('[data-ats-row]')];
        const filters = [...form.querySelectorAll('[data-filter]')];
        const size = page.querySelector('[data-ats-size]');
        const previous = page.querySelector('[data-ats-prev]'), next = page.querySelector('[data-ats-next]');
        let current = 1;
        function paint() {
            const matched = rows.filter(row => filters.every(input => {
                const query = input.value.trim().toLowerCase(), value = (row.dataset[input.dataset.filter] || '').toLowerCase();
                return !query || (input.tagName === 'SELECT' ? query === value : value.includes(query));
            }));
            const count = Number(size.value);
            current = Math.max(1, Math.min(current, Math.ceil(matched.length / count) || 1));
            rows.forEach(row => { row.hidden = true; });
            matched.slice((current - 1) * count, current * count).forEach(row => { row.hidden = false; });
            page.querySelector('[data-ats-empty]').hidden = matched.length > 0;
            page.querySelector('[data-ats-summary]').textContent = page.dataset.loadFailed === 'true' ? 'Records unavailable' : matched.length
                ? `Showing ${(current - 1) * count + 1}–${Math.min(current * count, matched.length)} of ${matched.length}` : 'No matching records';
            previous.disabled = current === 1; next.disabled = current * count >= matched.length;
        }
        filters.forEach(input => input.addEventListener(input.tagName === 'SELECT' ? 'change' : 'input', () => { current = 1; paint(); }));
        form.addEventListener('submit', event => { event.preventDefault(); current = 1; paint(); });
        size.addEventListener('change', () => { current = 1; paint(); });
        previous.addEventListener('click', () => { current--; paint(); });
        next.addEventListener('click', () => { current++; paint(); });
        paint();
    });
}());
