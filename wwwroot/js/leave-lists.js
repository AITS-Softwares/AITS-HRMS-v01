(function () {
    'use strict';
    const page = document.querySelector('.leave-record-page');
    if (!page) return;
    const form = page.querySelector('#allocationFilters');
    const allocation = !!form;
    const body = page.querySelector(allocation ? '#leaveAllocationRows' : '#leaveApplicationRows');
    if (!body) {
        form?.addEventListener('submit', event => event.preventDefault());
        return;
    }
    const rows = [...body.querySelectorAll(allocation ? '[data-allocation-id]' : '[data-leave-id]')];
    const filters = allocation
        ? { allocationId: form.elements.namedItem('id'), employee: form.elements.namedItem('employee'),
            employeeName: form.elements.namedItem('employeeName'), leaveType: form.elements.namedItem('leaveType'),
            leavePeriod: form.elements.namedItem('leavePeriod'), leavePolicy: form.elements.namedItem('leavePolicy') }
        : { leaveCode: page.querySelector('#leaveIdFilter'), employee: page.querySelector('#leaveEmployeeFilter'),
            employeeName: page.querySelector('#leaveNameFilter'), leaveType: page.querySelector('#leaveTypeFilter'),
            status: page.querySelector('#leaveStatusFilter') };
    const footer = page.querySelector(allocation ? '.allocation-pages' : '.leave-pagination');
    const summary = page.querySelector(allocation ? '#allocationPageSummary' : '#leavePageSummary');
    const sizeButtons = [...page.querySelectorAll(allocation ? '[data-size]' : '[data-leave-size]')];
    const key = allocation ? 'leaveAllocationPageSize' : 'leaveApplicationPageSize';
    let size = 20, current = 1, direction = -1;
    form?.addEventListener('submit', event => { event.preventDefault(); current = 1; paint(); });
    try { const saved = Number(sessionStorage.getItem(key)); if ([20, 50, 100, 200, 500].includes(saved)) size = saved; } catch (_) { }
    const empty = document.createElement('tr');
    const emptyCell = document.createElement('td');
    emptyCell.colSpan = allocation ? 6 : 5;
    emptyCell.className = 'text-center text-muted py-4';
    emptyCell.textContent = 'No records match these filters.';
    empty.appendChild(emptyCell); body.appendChild(empty);
    function nav(label, offset) {
        const button = document.createElement('button');
        button.type = 'button'; button.textContent = label;
        button.addEventListener('click', () => { current += offset; paint(); });
        footer?.appendChild(button); return button;
    }
    const previous = nav('Previous', -1), next = nav('Next', 1);
    function paint() {
        const queries = Object.entries(filters).map(([key, input]) => [key, input.value.trim().toLowerCase()]);
        const expired = allocation && form.elements.namedItem('expired').checked;
        const matched = rows.filter(row => queries.every(([key, query]) => !query || (key === 'status'
            ? (row.dataset[key] || '').toLowerCase() === query : (row.dataset[key] || '').toLowerCase().includes(query)))
            && (!expired || row.dataset.expired === 'true'))
            .sort((a, b) => direction * (Number(a.dataset[allocation ? 'allocationId' : 'leaveId']) - Number(b.dataset[allocation ? 'allocationId' : 'leaveId'])));
        current = Math.max(1, Math.min(current, Math.ceil(matched.length / size) || 1));
        rows.forEach(row => { row.hidden = true; });
        matched.forEach((row, index) => { body.appendChild(row); row.hidden = index < (current - 1) * size || index >= current * size; });
        empty.hidden = matched.length > 0;
        if (summary) summary.textContent = matched.length ? `Showing ${(current - 1) * size + 1}–${Math.min(current * size, matched.length)} of ${matched.length}` : 'No matching records';
        sizeButtons.forEach(button => button.classList.toggle('active', Number(button.dataset[allocation ? 'size' : 'leaveSize']) === size));
        previous.disabled = current === 1; next.disabled = current * size >= matched.length;
        page.querySelector('#leaveSortAscending')?.classList.toggle('active', direction === 1);
        page.querySelector('#leaveSortDescending')?.classList.toggle('active', direction === -1);
    }
    Object.values(filters).forEach(input => input.addEventListener(input.tagName === 'SELECT' ? 'change' : 'input', () => { current = 1; paint(); }));
    form?.elements.namedItem('expired').addEventListener('change', () => { current = 1; paint(); });
    for (const [id, value] of [['leaveSortAscending', 1], ['leaveSortDescending', -1]]) {
        page.querySelector('#' + id)?.addEventListener('click', () => { direction = value; current = 1; paint(); });
    }
    sizeButtons.forEach(button => button.addEventListener('click', () => {
        size = Number(button.dataset[allocation ? 'size' : 'leaveSize']); current = 1;
        try { sessionStorage.setItem(key, String(size)); } catch (_) { }
        paint();
    }));
    paint();
}());
