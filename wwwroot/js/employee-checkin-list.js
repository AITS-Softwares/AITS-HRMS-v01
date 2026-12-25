(() => {
    'use strict';
    const root = document.querySelector('[data-checkin-list]');
    if (!root) return;
    const body = root.querySelector('#checkinRows');
    const rows = Array.from(body.querySelectorAll('[data-row]'));
    const fields = ['checkinIdFilter', 'checkinEmployeeFilter', 'checkinNameFilter', 'checkinLogFilter'].map(id => document.getElementById(id));
    const size = document.getElementById('checkinPageSize');
    const previous = document.getElementById('checkinPrevious');
    const next = document.getElementById('checkinNext');
    const headers = Array.from(root.querySelectorAll('[data-sort]'));
    const collator = new Intl.Collator(undefined, { numeric: true, sensitivity: 'base' });
    let sort = 'time', direction = -1, page = 1;
    size.value = root.dataset.pageSize;
    const includes = (value, query) => (value || '').toLocaleLowerCase().includes(query.trim().toLocaleLowerCase());
    function render() {
        const matches = rows.filter(row => includes(row.dataset.employee, fields[0].value)
            && includes(row.dataset.employee + ' ' + row.dataset.name, fields[1].value)
            && includes(row.dataset.name, fields[2].value)
            && (!fields[3].value || (fields[3].value === 'unset' ? !row.dataset.log : row.dataset.log === fields[3].value)));
        matches.sort((a, b) => direction * collator.compare(a.dataset[sort] || '', b.dataset[sort] || '')
            || collator.compare(b.dataset.time || '', a.dataset.time || '') || collator.compare(a.dataset.code, b.dataset.code));
        const perPage = Number(size.value);
        const pages = Math.max(1, Math.ceil(matches.length / perPage));
        page = Math.min(Math.max(1, page), pages);
        rows.forEach(row => { row.hidden = true; });
        const fragment = document.createDocumentFragment();
        matches.forEach((row, index) => { row.hidden = index < (page - 1) * perPage || index >= page * perPage; fragment.append(row); });
        body.append(fragment);
        const failed = root.dataset.loadFailed === 'true';
        const empty = document.getElementById('checkinEmpty');
        empty.hidden = matches.length > 0;
        empty.firstElementChild.textContent = failed ? 'Check-ins are unavailable.' : rows.length ? 'No check-ins match these filters.' : 'No employee check-ins found.';
        document.getElementById('checkinResults').textContent = failed ? 'Records unavailable' : matches.length ? `${(page - 1) * perPage + 1}–${Math.min(page * perPage, matches.length)} of ${matches.length} check-ins` : '0 check-ins';
        document.getElementById('checkinPage').textContent = `Page ${page} of ${pages}`;
        previous.disabled = page <= 1; next.disabled = page >= pages;
        headers.forEach(button => {
            const active = button.dataset.sort === sort;
            button.closest('th').setAttribute('aria-sort', active ? direction === 1 ? 'ascending' : 'descending' : 'none');
            button.querySelector('span').textContent = active ? direction === 1 ? '↑' : '↓' : '↕';
        });
    }
    fields.forEach(field => field.addEventListener(field.tagName === 'SELECT' ? 'change' : 'input', () => { page = 1; render(); }));
    root.querySelector('form').addEventListener('submit', event => event.preventDefault());
    headers.forEach(button => button.addEventListener('click', () => {
        direction = sort === button.dataset.sort ? -direction : button.dataset.sort === 'time' ? -1 : 1;
        sort = button.dataset.sort; page = 1; render();
    }));
    size.addEventListener('change', () => { page = 1; render(); });
    previous.addEventListener('click', () => { page--; render(); });
    next.addEventListener('click', () => { page++; render(); });
    rows.forEach(row => row.addEventListener('click', event => {
        if (event.target.closest('a, button, input') || window.getSelection()?.toString()) return;
        window.location.assign(row.dataset.url);
    }));
    render();
})();
