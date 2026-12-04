(function () {
    'use strict';
    const departmentCompanies = JSON.parse(document.getElementById('employee-department-companies')?.textContent || '{}');
    const company = document.getElementById('Company');
    const pickers = new Map();
    const masterFields = new Set(['Company', 'Department', 'Designation', 'Branch']);

    document.querySelectorAll('select[data-link-picker]').forEach(function (select) {
        const options = Array.from(select.options).map(option => ({ value: option.value, text: option.text }))
            .filter(option => option.value);
        const isMaster = masterFields.has(select.id);
        const shell = document.createElement('div');
        shell.className = 'employee-link-picker'
            + (select.id === 'ReportsTo'
                ? ' employee-link-picker--reports-to'
                : '');
        const input = document.createElement('input');
        input.type = 'text';
        input.autocomplete = 'off';
        input.id = select.id + '-search';
        input.setAttribute('aria-label', select.id);
        input.placeholder = select.options[0] ? select.options[0].text : 'Search';
        input.value = select.selectedOptions[0]?.value ? select.selectedOptions[0].text : '';
        if (isMaster) input.required = select.required;
        const menu = document.createElement('div');
        menu.className = 'employee-link-picker-menu';
        shell.append(input, menu);
        select.hidden = true;
        select.parentNode.insertBefore(shell, select);

        function allowed(option) {
            const owner = departmentCompanies[option.value];
            return select.id !== 'Department' || !owner || owner === company?.value;
        }

        function draw(showAll = false) {
            const query = showAll ? '' : input.value.trim().toLowerCase();
            const matches = options.filter(function (option) {
                const searchable = select.id === 'ReportsTo'
                    ? option.value + ' ' + option.text
                    : option.text;

                return allowed(option)
                    && searchable.toLowerCase().includes(query);
            });
            menu.innerHTML = '';
            matches.forEach(function (option) {
                const item = document.createElement('button');
                item.type = 'button';
                item.className = 'employee-link-picker-option';
                if (select.id === 'ReportsTo') {
                    const employeeId = document.createElement('strong');
                    employeeId.className = 'reports-to-id';
                    employeeId.textContent = option.value;

                    const employeeName = document.createElement('span');
                    employeeName.className = 'reports-to-name';
                    employeeName.textContent = option.text;

                    item.append(employeeId, employeeName);
                } else {
                    item.textContent = option.text;
                }
                item.onclick = function () {
                    select.value = option.value;
                    input.value = option.text;
                    input.setCustomValidity('');
                    select.dispatchEvent(new Event('change', { bubbles: true }));
                    menu.classList.remove('show');
                };
                menu.appendChild(item);
            });
            if (!matches.length) {
                const empty = document.createElement('div');
                empty.textContent = select.id === 'Department' && !company?.value
                    ? 'Select a Company first.' : 'No matching options found.';
                menu.appendChild(empty);
            }
            if (select.dataset.createUrl) {
                const create = document.createElement('a');
                create.className = 'employee-link-picker-create';
                create.href = select.dataset.createUrl;
                create.textContent = '+ ' + select.dataset.createLabel;
                menu.appendChild(create);
            }
        }

        input.addEventListener('focus', function () { draw(true); menu.classList.add('show'); });
        input.addEventListener('input', function () {
            if (isMaster) {
                const text = input.value.trim();
                const match = options.find(option => allowed(option) && option.text.toLowerCase() === text.toLowerCase());
                select.value = match ? match.value : '';
                input.setCustomValidity(text && !match ? 'Choose a matching option from the list.' : '');
                select.dispatchEvent(new Event('change', { bubbles: true }));
            }
            draw();
            menu.classList.add('show');
        });
        document.addEventListener('click', function (event) {
            if (!shell.contains(event.target)) menu.classList.remove('show');
        });
        pickers.set(select.id, { select, input, options, allowed, draw });
    });

    company?.addEventListener('change', function () {
        const department = pickers.get('Department');
        if (!department) return;
        const current = department.options.find(option => option.value === department.select.value);
        if (current && !department.allowed(current)) {
            department.select.value = '';
            department.input.value = '';
            department.input.setCustomValidity('');
        }
        department.draw();
    });

    // The edit form uses novalidate. Validate master pickers explicitly so typed
    // text cannot silently submit a previously selected, different master value.
    const forms = new Set(Array.from(pickers.values()).filter(p => masterFields.has(p.select.id)).map(p => p.select.form));
    forms.forEach(form => form?.addEventListener('submit', function (event) {
        for (const picker of pickers.values()) {
            if (picker.select.form !== form || !masterFields.has(picker.select.id)) continue;
            if (picker.input.checkValidity()) continue;
            event.preventDefault();
            document.querySelector('[data-employee-tab="overview"]')?.click();
            picker.input.reportValidity();
            break;
        }
    }));
}());
