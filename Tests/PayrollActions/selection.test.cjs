const test = require('node:test');
const assert = require('node:assert/strict');
const vm = require('node:vm');
const fs = require('node:fs');
const path = require('node:path');
const source = fs.readFileSync(path.join(__dirname, '../../wwwroot/js/payroll-entry-actions.js'), 'utf8');
const approvalSource = fs.readFileSync(path.join(__dirname, '../../wwwroot/js/approval-workflows.js'), 'utf8');
const payrollDetailSource = fs.readFileSync(path.join(__dirname, '../../Views/HR/CreateSalaryRegister.cshtml'), 'utf8');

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
    assert.doesNotMatch(payrollDetailSource, /getEmployeesButton\.textContent\s*=\s*'Save'/);
    assert.match(payrollDetailSource, /Keep Selected Employees/);
    assert.match(payrollDetailSource, /Pending Review/);
});
