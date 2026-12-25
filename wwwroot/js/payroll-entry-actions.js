(function () {
    'use strict';
    const form = document.getElementById('payrollEntryActionsForm');
    if (!form) return;
    const rows = Array.from(form.querySelectorAll('[data-payroll-entry-id]'));
    const selectAll = document.getElementById('payrollSelectAll');
    const count = document.getElementById('payrollSelectionCount');
    const menu = document.getElementById('payrollActionsMenu');
    const summary = menu.querySelector('summary');
    document.addEventListener('click', function (event) {
        if (menu.open && !menu.contains(event.target)) menu.open = false;
    });
    document.addEventListener('keydown', function (event) {
        if (event.key === 'Escape' && menu.open) {
            menu.open = false;
            summary.focus();
        }
    });
    const buttons = Array.from(menu.querySelectorAll('[data-payroll-action]'));
    const search = document.getElementById('payrollEntryIdSearch');
    const actionInput = document.getElementById('payrollBulkAction');
    const valueInput = document.getElementById('payrollBulkValue');
    const dialog = document.getElementById('payrollActionDialog');
    const value = document.getElementById('payrollActionValue');
    const status = document.getElementById('payrollActionStatus');
    let busy = false;
    const selected = () => rows.filter(row => !row.hidden && row.querySelector('.payroll-row-select').checked);
    function update() {
        const chosen = selected();
        const visible = rows.filter(row => !row.hidden && !row.querySelector('.payroll-row-select').disabled);
        count.textContent = chosen.length + ' item' + (chosen.length === 1 ? '' : 's') + ' selected';
        if (selectAll) {
            selectAll.checked = visible.length > 0 && chosen.length === visible.length;
            selectAll.indeterminate = chosen.length > 0 && chosen.length < visible.length;
        }
        summary.setAttribute('aria-disabled', String(busy || chosen.length === 0));
        buttons.forEach(button => {
            const action = button.dataset.payrollAction;
            button.disabled = busy || button.dataset.permitted !== 'true' || chosen.length === 0
                || action === 'edit' && chosen.length > 1 && !chosen.every(row => row.dataset.docstatus === '0')
                || ['submit', 'delete'].includes(action) && !chosen.every(row => row.dataset.docstatus === '0')
                || action === 'cancel' && !chosen.every(row => row.dataset.docstatus === '1')
                || action === 'payout' && chosen.some(row => row.dataset.docstatus === '2' || row.dataset.docstatus === '-1');
        });
        rows.forEach(row => row.classList.toggle('is-selected', row.querySelector('.payroll-row-select').checked));
        if (chosen.length === 0) menu.open = false;
    }
    rows.forEach(row => row.querySelector('.payroll-row-select').addEventListener('change', update));
    selectAll?.addEventListener('change', function () {
        rows.filter(row => !row.hidden).forEach(row => {
            const checkbox = row.querySelector('.payroll-row-select');
            if (!checkbox.disabled) checkbox.checked = selectAll.checked;
        });
        update();
    });
    const companyFilter = document.getElementById('payrollEntryCompanyFilter');
    const frequencyFilter = document.getElementById('payrollEntryFrequencyFilter');
    const statusFilter = document.getElementById('payrollEntryStatusFilter');
    function filterRows() {
        const query = search.value.trim().toLowerCase();
        const company = companyFilter?.value.trim().toLowerCase() || '';
        const frequency = frequencyFilter?.value.trim().toLowerCase() || '';
        const statusValue = statusFilter?.value.toLowerCase() || '';
        rows.forEach(row => {
            row.hidden = (!!query && !row.dataset.payrollEntryId.toLowerCase().includes(query))
                || (!!company && !(row.dataset.company || '').toLowerCase().includes(company))
                || (!!frequency && !(row.dataset.frequency || '').toLowerCase().includes(frequency))
                || (!!statusValue && (row.dataset.status || '').toLowerCase() !== statusValue);
            if (row.hidden) row.querySelector('.payroll-row-select').checked = false;
        });
        const noMatches = document.getElementById('payrollNoMatches');
        if (noMatches) noMatches.hidden = rows.some(row => !row.hidden);
        update();
    }
    [search, companyFilter, frequencyFilter].forEach(input => input?.addEventListener('input', filterRows));
    statusFilter?.addEventListener('change', filterRows);
    summary.addEventListener('click', event => { if (busy || selected().length === 0) event.preventDefault(); });
    const descriptions = {
        edit: 'Update one field on all selected draft Payroll Entries. Enter the exact ERPNext linked value, or leave an optional field blank to clear it.',
        submit: 'Submit the selected Payroll Entries in ERPNext? This can also create Salary Slips and accounting records.',
        cancel: 'Cancel the selected Payroll Entries? ERPNext may cancel or delete linked Salary Slips and reverse linked journals.',
        delete: 'Permanently delete the selected draft Payroll Entries? Entries with linked active Salary Slips will be rejected.',
        assign: 'Assign the selected entries to ERPNext users. ERPNext applies its document-sharing and notification rules.',
        'clear-assignment': 'Remove all current assignees from the selected Payroll Entries?',
        'assignment-rule': 'Evaluate the configured ERPNext assignment rules for the selected entries? No assignment is made if no rule matches.',
        tags: 'Add tags to the selected Payroll Entries.',
        payout: 'Prepare draft bank/cash entries for the selected payrolls? All employee Salary Slips must be submitted. Existing payout entries are reused. Review and post drafts separately; this action does not transfer money.'
    };
    buttons.forEach(button => button.addEventListener('click', function () {
        if (button.disabled || busy) return;
        const chosen = selected();
        const action = button.dataset.payrollAction;
        menu.open = false;
        if (action === 'edit' && chosen.length === 1) { location.assign(chosen[0].querySelector('[data-payroll-detail-link]').href); return; }
        actionInput.value = action;
        valueInput.value = '';
        if (action === 'export') { form.requestSubmit(); return; }
        document.getElementById('payrollActionTitle').textContent = button.textContent;
        document.getElementById('payrollActionDescription').textContent = descriptions[action];
        document.getElementById('payrollActionEntries').textContent = chosen.map(row => row.dataset.payrollEntryId).join(', ');
        document.getElementById('payrollActionFieldGroup').hidden = action !== 'edit';
        document.getElementById('payrollActionValueGroup').hidden = !['assign', 'tags', 'edit'].includes(action);
        document.getElementById('payrollActionValueLabel').textContent = action === 'assign' ? 'ERPNext user emails, separated by commas' : action === 'edit' ? 'New value (blank clears an optional field)' : 'Tags, separated by commas';
        value.value = '';
        value.required = ['assign', 'tags'].includes(action);
        dialog.showModal();
    }));
    document.getElementById('payrollActionDismiss').addEventListener('click', () => dialog.close());
    document.getElementById('payrollActionConfirm').addEventListener('click', function () {
        if (value.required && !value.value.trim()) { value.setCustomValidity('Enter at least one value.'); value.reportValidity(); return; }
        value.setCustomValidity('');
        valueInput.value = value.value.trim();
        document.getElementById('payrollBulkField').value = document.getElementById('payrollActionField').value;
        dialog.close();
        form.requestSubmit();
    });
    value.addEventListener('input', () => value.setCustomValidity(''));
    form.addEventListener('submit', function (event) {
        if (busy || selected().length === 0 || !actionInput.value) { event.preventDefault(); return; }
        if (actionInput.value !== 'export') {
            busy = true;
            // Keep selected checkboxes enabled so their IDs are included in the POST.
            update();
            status.textContent = 'Processing selected Payroll Entries. Please wait; do not submit again.';
        }
    });
    update();
}());
