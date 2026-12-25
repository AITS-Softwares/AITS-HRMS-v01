(() => {
    'use strict';
    const form = document.getElementById('salarySlipForm');
    if (!form) return;
    const data = JSON.parse(document.getElementById('salarySlipData').textContent);
    const buttons = Array.from(form.querySelectorAll('[data-tab]'));
    function activate(button) {
        buttons.forEach(item => {
            const active = item === button;
            item.classList.toggle('active', active);
            item.setAttribute('aria-selected', String(active));
            document.getElementById(item.dataset.tab).classList.toggle('active', active);
        });
    }
    form.querySelector('.tab-row').setAttribute('role', 'tablist');
    buttons.forEach(button => {
        button.id = 'tab-' + button.dataset.tab;
        button.setAttribute('role', 'tab');
        button.setAttribute('aria-controls', button.dataset.tab);
        const panel = document.getElementById(button.dataset.tab);
        panel.setAttribute('role', 'tabpanel');
        panel.setAttribute('aria-labelledby', button.id);
        button.addEventListener('click', () => activate(button));
        button.addEventListener('keydown', event => {
            if (!['ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(event.key)) return;
            event.preventDefault();
            const index = buttons.indexOf(button);
            const target = event.key === 'Home' ? buttons[0] : event.key === 'End' ? buttons.at(-1)
                : buttons[(index + (event.key === 'ArrowRight' ? 1 : -1) + buttons.length) % buttons.length];
            activate(target); target.focus();
        });
    });
    activate(buttons[0]);
    form.addEventListener('invalid', event => {
        const panel = event.target.closest('.tab-pane');
        if (panel) activate(buttons.find(button => button.dataset.tab === panel.id));
    }, true);

    form.querySelectorAll('.field-label').forEach((label, index) => {
        const input = label.nextElementSibling;
        if (!input || !input.matches('input, select')) return;
        input.id ||= 'salary-slip-field-' + index;
        label.htmlFor = input.id;
    });

    window.addSlipRow = (bodyId, emptyId, component = '', amount = '') => {
        const body = document.getElementById(bodyId);
        document.getElementById(emptyId)?.remove();
        const earning = bodyId === 'earningsBody';
        const prefix = earning ? 'Earnings' : 'Deductions';
        const row = body.insertRow();
        row.insertCell().className = 'row-number';
        const select = document.createElement('select');
        select.name = prefix + 'Components'; select.required = true;
        select.className = 'erp-select'; select.setAttribute('aria-label', prefix + ' component');
        select.add(new Option('Select component', ''));
        (earning ? data.earnings : data.deductions).forEach(value => select.add(new Option(value, value)));
        if (component && !Array.from(select.options).some(option => option.value === component)) select.add(new Option(component, component));
        select.value = component;
        row.insertCell().append(select);
        const input = document.createElement('input');
        input.type = 'number'; input.step = '0.01'; input.min = '0'; input.required = true;
        input.name = prefix + 'Amounts'; input.value = amount;
        input.setAttribute('aria-label', prefix + ' amount');
        row.insertCell().append(input);
        const remove = document.createElement('button');
        remove.type = 'button'; remove.className = 'remove-row'; remove.textContent = 'Remove';
        remove.setAttribute('aria-label', 'Remove ' + prefix.toLowerCase() + ' row');
        remove.addEventListener('click', () => {
            row.remove(); renumber(body);
            if (!body.rows.length) {
                const empty = body.insertRow(); empty.id = emptyId;
                const cell = empty.insertCell(); cell.colSpan = 4; cell.className = 'empty-cell'; cell.textContent = 'No components added';
            }
        });
        row.insertCell().append(remove); renumber(body);
    };
    function renumber(body) {
        body.querySelectorAll('.row-number').forEach((cell, index) => { cell.textContent = index + 1; });
    }
    if (data.submitted) {
        Object.entries(data.submitted).forEach(([name, values]) => {
            const field = form.elements.namedItem(name);
            if (!field || field instanceof RadioNodeList || name === '__RequestVerificationToken') return;
            if (field.type === 'checkbox') field.checked = values.includes('on');
            else field.value = values[0] || '';
        });
        ['Earnings', 'Deductions'].forEach(prefix => {
            const components = data.submitted[prefix + 'Components'] || [];
            const amounts = data.submitted[prefix + 'Amounts'] || [];
            const body = prefix.toLowerCase() + 'Body';
            const empty = prefix.toLowerCase() + 'Empty';
            components.forEach((component, index) => window.addSlipRow(body, empty, component, amounts[index] || ''));
        });
    }
    const employee = document.getElementById('salarySlipEmployee');
    const company = document.getElementById('salarySlipCompany');
    employee.addEventListener('change', () => {
        const selected = data.employees.find(item => item.Id === employee.value);
        if (selected) company.value = selected.Company;
    });
    form.addEventListener('submit', () => {
        const save = form.querySelector('[type="submit"]');
        save.disabled = true; save.textContent = 'Saving…';
    });
})();
