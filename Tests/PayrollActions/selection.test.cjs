const test = require('node:test');
const assert = require('node:assert/strict');
const vm = require('node:vm');
const fs = require('node:fs');
const path = require('node:path');
const source = fs.readFileSync(path.join(__dirname, '../../wwwroot/js/payroll-entry-actions.js'), 'utf8');
const approvalSource = fs.readFileSync(path.join(__dirname, '../../wwwroot/js/approval-workflows.js'), 'utf8');
const payrollDetailSource = fs.readFileSync(path.join(__dirname, '../../Views/HR/CreateSalaryRegister.cshtml'), 'utf8');
test('native payroll buttons replace Actions only when no custom workflow is configured', () => {
    const start = approvalSource.indexOf('                showMessage(processingMessage);');
    const end = approvalSource.indexOf("                panel.querySelector('.wf-pending')", start);
    for (const configured of [false, true]) {
        for (const queued of [false, true]) {
            const nativeButton = { hidden: true };
            const trigger = {};
            vm.runInNewContext(approvalSource.slice(start, end), {
                result: { configured, canProcess: true, docStatus: 1, processingStatus: queued ? 'Queued' : 'Submitted' },
                panel: { dataset: { module: 'Payroll Entry' } }, trigger, state: {},
                showMessage() {}, processingMessage: '',
                document: { querySelectorAll: () => [nativeButton] }
            });
            assert.equal(trigger.hidden, !configured);
            assert.equal(nativeButton.hidden, configured || queued);
        }
    }
});
test('payroll Actions follow native document stages and preserve workflow transitions', () => {
    const context = {};
    const start = approvalSource.indexOf('    function payrollProcessingActionVisible');
    const end = approvalSource.indexOf('    document.querySelectorAll', start);
    vm.runInNewContext(approvalSource.slice(start, end) + '\nglobalThis.visible = payrollProcessingActionVisible;', context);
    const visible = context.visible;
    const draft = { configured: false, docStatus: 0, salarySlipsCreated: false, salarySlipsSubmitted: false };
    assert.equal(visible('submit-entry', draft), false);
    assert.equal(visible('submit-entry', { ...draft, configured: true }), false);
    assert.equal(visible('submit-slips', draft), false);
    const submitted = { ...draft, docStatus: 1 };
    assert.equal(visible('create-slips', submitted), false);
    assert.equal(visible('create-slips', { ...submitted, processingStatus: 'Failed' }), true);
    assert.equal(visible('cancel-entry', submitted), false);
    assert.equal(visible('cancel-entry', { ...submitted, configured: true }), false);
    assert.equal(visible('submit-slips', { ...submitted, salarySlipsCreated: true }), true);
    assert.equal(visible('create-slips', { ...submitted, salarySlipsCreated: true }), false);
    assert.equal(visible('payout', { ...submitted, salarySlipsSubmitted: true }), true);
    assert.equal(visible('submit-slips', { ...submitted, salarySlipsCreated: true, salarySlipsSubmitted: true }), false);
    for (const kind of ['submit-entry', 'cancel-entry', 'create-slips', 'submit-slips', 'payout']) {
        assert.equal(visible(kind, { ...submitted, docStatus: 2 }), false);
        assert.equal(visible(kind, { ...submitted, processingStatus: 'Queued' }), false);
    }
});

test('payroll details enables salary slip creation only for checked employees', () => {
    function control() {
        return { checked: false, disabled: false, textContent: '', handlers: {},
            addEventListener(event, handler) { this.handlers[event] = handler; },
            change() { this.handlers.change(); } };
    }
    const selectAll = control();
    const createSlips = control();
    const removeEmployees = control();
    const employees = [control(), control()];
    const nodes = { selectAllPayrollEmployees: selectAll, createSalarySlipsButton: createSlips,
        deletePayrollEmployeesButton: removeEmployees };
    const start = payrollDetailSource.indexOf('        const selectAllPayrollEmployees =');
    const end = payrollDetailSource.lastIndexOf('    })();');
    assert.ok(start >= 0 && end > start);
    vm.runInNewContext(payrollDetailSource.slice(start, end), {
        document: { getElementById: id => nodes[id], querySelectorAll: () => employees }
    });
    assert.equal(createSlips.disabled, true);
    assert.equal(removeEmployees.disabled, true);
    employees[0].checked = true;
    employees[0].change();
    assert.equal(createSlips.disabled, false);
    assert.equal(createSlips.textContent, 'Create Salary Slip (1)');
    assert.equal(selectAll.indeterminate, true);
    selectAll.checked = true;
    selectAll.change();
    assert.ok(employees.every(employee => employee.checked));
    assert.equal(createSlips.textContent, 'Create Salary Slip (2)');
    selectAll.checked = false;
    selectAll.change();
    assert.ok(employees.every(employee => !employee.checked));
    assert.equal(createSlips.disabled, true);
    assert.equal(removeEmployees.disabled, true);
});

function setup() {
    function element(extra = {}) {
        return Object.assign({ value: '', hidden: false, checked: false, disabled: false, dataset: {}, handlers: {},
            addEventListener(name, fn) { this.handlers[name] = fn; },
            fire(name) { const e = { prevented: false, preventDefault() { this.prevented = true; } }; this.handlers[name]?.(e); return e; },
            setAttribute() {}, classList: { toggle() {} }, setCustomValidity() {}, reportValidity() {},
            showModal() { this.open = true; }, close() { this.open = false; }, focus() { this.focused = true; }
        }, extra);
    }
    const ids = ['payrollEntryActionsForm', 'payrollSelectAll', 'payrollSelectionCount', 'payrollActionsMenu',
        'payrollEntryIdSearch', 'payrollBulkAction', 'payrollBulkValue', 'payrollBulkField', 'payrollActionDialog',
        'payrollActionValue', 'payrollActionStatus', 'payrollActionTitle', 'payrollActionDescription',
        'payrollActionEntries', 'payrollActionFieldGroup', 'payrollActionValueGroup', 'payrollActionValueLabel',
        'payrollActionField', 'payrollActionDismiss', 'payrollActionConfirm'];
    const nodes = Object.fromEntries(ids.map(id => [id, element()]));
    const buttons = Object.fromEntries(['edit', 'export', 'submit', 'cancel', 'delete', 'assign', 'clear-assignment', 'assignment-rule', 'tags', 'payout']
        .map(action => [action, element({ dataset: { payrollAction: action, permitted: 'true' }, textContent: action })]));
    const rows = ['0', '0', '1', '2'].map((status, i) => {
        const checkbox = element();
        return element({ dataset: { payrollEntryId: 'PR-' + i, docstatus: status }, checkbox,
            querySelector: s => s === '.payroll-row-select' ? checkbox : { href: '/HR/PayrollEntryDetails?id=PR-' + i } });
    });
    const form = nodes.payrollEntryActionsForm;
    form.querySelectorAll = () => rows;
    let submissions = 0;
    form.requestSubmit = () => { if (!form.fire('submit').prevented) submissions++; };
    const summary = element();
    nodes.payrollActionsMenu.querySelector = () => summary;
    nodes.payrollActionsMenu.contains = target => target === summary || Object.values(buttons).includes(target);
    nodes.payrollActionsMenu.querySelectorAll = () => Object.values(buttons);
    const location = { assign(url) { this.url = url; } };
    const document = element({ getElementById: id => nodes[id] });
    vm.runInNewContext(source, { document, location });
    const choose = (...indices) => { rows.forEach((r, i) => { r.checkbox.checked = indices.includes(i); }); rows[0].checkbox.fire('change'); };
    return { nodes, buttons, rows, choose, location, document, summary, submissions: () => submissions };
}

test('menu closes outside and on Escape, but keeps inside clicks open', () => {
    const s = setup(); s.choose(0);
    const menu = s.nodes.payrollActionsMenu; menu.open = true;
    s.document.handlers.click({ target: s.buttons.export });
    assert.equal(menu.open, true);
    s.document.handlers.click({ target: {} });
    assert.equal(menu.open, false);
    menu.open = true;
    s.document.handlers.keydown({ key: 'Escape' });
    assert.equal(menu.open, false);
    assert.equal(s.summary.focused, true);
    assert.equal(s.submissions(), 0);
});

test('selection enables only valid state actions', () => {
    const s = setup();
    assert.ok(s.buttons.submit.disabled);
    s.choose(0, 1);
    assert.equal(s.nodes.payrollSelectionCount.textContent, '2 items selected');
    assert.equal(s.buttons.submit.disabled, false);
    assert.equal(s.buttons.cancel.disabled, true);
    s.choose(0, 2);
    assert.equal(s.buttons.submit.disabled, true);
    assert.equal(s.buttons.edit.disabled, true);
    s.choose(3);
    assert.equal(s.buttons.payout.disabled, true);
});

test('filter clears hidden selections; select all affects visible rows', () => {
    const s = setup(); s.choose(0, 1);
    s.nodes.payrollEntryIdSearch.value = 'PR-2'; s.nodes.payrollEntryIdSearch.fire('input');
    assert.equal(s.rows[0].checkbox.checked, false);
    s.nodes.payrollSelectAll.checked = true; s.nodes.payrollSelectAll.fire('change');
    assert.deepEqual(s.rows.map(r => r.checkbox.checked), [false, false, true, false]);
});

test('single edit navigates; bulk edit asks for field and confirms once', () => {
    const s = setup(); s.choose(0); s.buttons.edit.fire('click');
    assert.match(s.location.url, /PR-0/);
    s.choose(0, 1); s.buttons.edit.fire('click');
    assert.equal(s.nodes.payrollActionDialog.open, true);
    assert.equal(s.nodes.payrollActionFieldGroup.hidden, false);
    s.nodes.payrollActionField.value = 'branch'; s.nodes.payrollActionValue.value = 'Branch A';
    s.nodes.payrollActionConfirm.fire('click'); s.nodes.payrollEntryActionsForm.requestSubmit();
    assert.equal(s.submissions(), 1);
    assert.equal(s.nodes.payrollBulkField.value, 'branch');
    assert.equal(s.rows[0].checkbox.disabled, false);
});

test('export allows another action without locking the page', () => {
    const s = setup(); s.choose(0); s.buttons.export.fire('click');
    assert.equal(s.submissions(), 1);
    assert.equal(s.buttons.submit.disabled, false);
    s.buttons.submit.fire('click');
    assert.equal(s.nodes.payrollActionDialog.open, true);
    assert.equal(s.submissions(), 1);
    s.nodes.payrollActionDismiss.fire('click');
    assert.equal(s.submissions(), 1);
});

test('payroll employee selection does not trigger the unsaved-form approval guard', () => {
    assert.match(approvalSource, /\.payroll-employee-select,#selectAllPayrollEmployees/);
    assert.match(approvalSource, /snapshot\.canSelectPayrollEmployees/);
    assert.match(approvalSource, /#keepPayrollEmployeesButton,#deletePayrollEmployeesButton/);
    const getEmployees = { textContent: 'Get Employees', dataset: {}, hasFormAction: true,
        removeAttribute(name) { if (name === 'formaction') this.hasFormAction = false; } };
    const form = { handlers: {}, addEventListener(event, handler) { this.handlers[event] = handler; } };
    const start = payrollDetailSource.indexOf('        const getEmployeesButton =');
    const end = payrollDetailSource.indexOf('        const selectAllPayrollEmployees =', start);
    assert.ok(start >= 0 && end > start);
    vm.runInNewContext(payrollDetailSource.slice(start, end), {
        document: { getElementById: id => id === 'getEmployeesButton' ? getEmployees : null,
            querySelector: () => form }
    });
    form.handlers.change({ target: { matches: () => true } });
    assert.equal(getEmployees.textContent, 'Get Employees');
    assert.equal(getEmployees.hasFormAction, true);
    form.handlers.input({ target: { matches: () => false } });
    assert.equal(getEmployees.textContent, 'Save');
    assert.equal(getEmployees.hasFormAction, false);
});
