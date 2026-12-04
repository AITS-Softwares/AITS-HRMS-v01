(function () {
    'use strict';

    const main = document.querySelector('.main-content');
    if (!main) return;

    const route = decodeURIComponent(location.pathname.split('/').filter(Boolean).pop() || '').toLowerCase();
    if (/^(create|edit|new|details?)/.test(route) || /details?$/.test(route)) return;

    if (main.querySelector('[data-live-filter], .employee-filter-bar, input[type="search"], .filter, .filters, .search-box, form[method="get"]')) return;

    const excluded = 'form, .modal, [role="dialog"], .master-attachment-modal, .employee-attachment-modal, [data-no-list-filter]';
    const candidates = [...main.querySelectorAll('table')].filter(table =>
        !table.closest(excluded) && table.querySelector('thead') && table.querySelector('tbody tr td:not([colspan])'));

    candidates.forEach((table, tableIndex) => {
        const insertionPoint = table.closest('.table-responsive') || table;
        const host = insertionPoint.parentElement;
        if (!host) return;
        const headers = [...table.querySelectorAll('thead tr:first-child th')].map((header, index) => ({
            index,
            label: header.textContent.replace(/\s+/g, ' ').trim() || `Column ${index + 1}`
        }));
        if (!headers.length) return;

        table.dataset.hrmsFilterTable = String(tableIndex);
        const toolbar = document.createElement('div');
        toolbar.className = 'hrms-list-filter';
        toolbar.dataset.hrmsListFilter = '';
        toolbar.innerHTML = `
            <label class="hrms-list-filter__search"><span class="hrms-list-filter__search-icon" aria-hidden="true">⌕</span><input type="search" placeholder="Search this list" aria-label="Search this list" autocomplete="off"></label>
            <button type="button" class="hrms-list-filter__toggle" aria-expanded="false"><span aria-hidden="true">☷</span> Filter</button>
            <button type="button" class="hrms-list-filter__reset">Reset</button>
            <div class="hrms-list-filter__panel" hidden>
                <label class="hrms-list-filter__field"><span>Column</span><select aria-label="Choose a column"></select></label>
                <label class="hrms-list-filter__field"><span>Contains</span><input type="search" placeholder="Enter a value" aria-label="Filter value" autocomplete="off"></label>
                <button type="button" class="hrms-list-filter__add">Add filter</button>
                <div class="hrms-list-filter__chips" aria-live="polite"></div>
            </div>
            <span class="hrms-list-filter__count" role="status" aria-live="polite"></span>`;

        const select = toolbar.querySelector('select');
        headers.forEach(header => {
            const option = document.createElement('option');
            option.value = String(header.index);
            option.textContent = header.label;
            select.appendChild(option);
        });
        host.insertBefore(toolbar, insertionPoint);

        const queryInput = toolbar.querySelector('.hrms-list-filter__search input');
        const valueInput = toolbar.querySelector('.hrms-list-filter__field input');
        const filterPanel = toolbar.querySelector('.hrms-list-filter__panel');
        const filterToggle = toolbar.querySelector('.hrms-list-filter__toggle');
        const chips = toolbar.querySelector('.hrms-list-filter__chips');
        const rows = [...table.querySelectorAll('tbody tr')].filter(row => row.querySelector('td:not([colspan])'));
        const activeFilters = [];

        const apply = () => {
            const query = queryInput.value.trim().toLocaleLowerCase();
            let visible = 0;
            rows.forEach(row => {
                const cells = [...row.cells];
                const matchesQuery = !query || row.textContent.toLocaleLowerCase().includes(query);
                const matchesFilters = activeFilters.every(filter =>
                    (cells[filter.column]?.textContent || '').toLocaleLowerCase().includes(filter.value));
                row.hidden = !(matchesQuery && matchesFilters);
                if (!row.hidden) visible++;
            });
            toolbar.querySelector('.hrms-list-filter__count').textContent = `${visible} of ${rows.length} rows`;
        };

        const drawFilters = () => {
            chips.replaceChildren();
            activeFilters.forEach((filter, filterIndex) => {
                const chip = document.createElement('span');
                chip.className = 'hrms-list-filter__chip';
                const label = document.createElement('span');
                label.textContent = `${headers[filter.column]?.label || 'Column'} contains “${filter.value}”`;
                const remove = document.createElement('button');
                remove.type = 'button';
                remove.setAttribute('aria-label', `Remove filter ${label.textContent}`);
                remove.textContent = '×';
                remove.addEventListener('click', () => { activeFilters.splice(filterIndex, 1); drawFilters(); apply(); });
                chip.append(label, remove);
                chips.appendChild(chip);
            });
        };

        queryInput.addEventListener('input', apply);
        filterToggle.addEventListener('click', () => {
            const open = filterPanel.hidden;
            filterPanel.hidden = !open;
            filterToggle.setAttribute('aria-expanded', String(open));
        });
        toolbar.querySelector('.hrms-list-filter__add').addEventListener('click', () => {
            const value = valueInput.value.trim().toLocaleLowerCase();
            if (!value) { valueInput.focus(); return; }
            activeFilters.push({ column: Number(select.value), value });
            valueInput.value = '';
            drawFilters();
            apply();
        });
        toolbar.querySelector('.hrms-list-filter__reset').addEventListener('click', () => {
            queryInput.value = '';
            valueInput.value = '';
            activeFilters.splice(0);
            drawFilters();
            apply();
        });
        apply();
    });
}());
