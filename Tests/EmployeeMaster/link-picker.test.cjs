const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const path = require('node:path');

function setup() {
    class Element {
        constructor(tag = '') {
            this.tag = tag; this.children = []; this.listeners = {}; this.value = '';
            this.classList = { add() {}, remove() {} }; this.dataset = {};
        }
        append(...children) { this.children.push(...children); }
        appendChild(child) { this.children.push(child); }
        set innerHTML(value) { this.children = []; }
        setAttribute() {}
        addEventListener(name, handler) { (this.listeners[name] ??= []).push(handler); }
        dispatchEvent(event) { for (const handler of this.listeners[event.type] ?? []) handler(event); }
        setCustomValidity(message) { this.validationMessage = message; }
        checkValidity() { return !this.validationMessage && (!this.required || !!this.value); }
        reportValidity() { this.reported = true; }
        insertBefore(shell) { this.shell = shell; }
        get selectedOptions() { return this.options.filter(option => option.value === this.value); }
    }
    const form = new Element('form');
    const selects = {};
    for (const [id, values] of Object.entries({
        Company: ['Company A', 'Company B'], Department: ['Dept A', 'Dept B'],
        Designation: ['Engineer', 'Manager', 'Analyst', 'Designer', 'Consultant', 'Developer', 'Director'], Branch: ['Main']
    })) {
        const select = new Element('select');
        select.id = id; select.form = form; select.parentNode = new Element();
        select.options = ['', ...values].map(value => ({ value, text: value || 'Select ' + id }));
        select.value = values[0]; select.required = id === 'Company';
        selects[id] = select;
    }
    const document = {
        getElementById(id) {
            return id === 'employee-department-companies'
                ? { textContent: JSON.stringify({ 'Dept A': 'Company A', 'Dept B': 'Company B' }) }
                : selects[id];
        },
        querySelectorAll() { return Object.values(selects); },
        querySelector() { return { click() {} }; },
        createElement(tag) { return new Element(tag); },
        addEventListener() {}
    };
    vm.runInNewContext(fs.readFileSync(path.join(__dirname, '../../wwwroot/js/employee-master-links.js'), 'utf8'),
        { document, Event: class { constructor(type) { this.type = type; } } });
    function picker(id) {
        const [input, menu] = selects[id].parentNode.shell.children;
        return { select: selects[id], input, menu };
    }
    function type(id, value) {
        const p = picker(id); p.input.value = value; p.input.dispatchEvent({ type: 'input' }); return p;
    }
    return { form, picker, type };
}

test('Department choices belong to the selected company', () => {
    const { type } = setup();
    const department = type('Department', '');
    assert.deepEqual(department.menu.children.filter(x => x.tag === 'button').map(x => x.textContent), ['Dept A']);
});
test('Opening a selected field shows every option, including those after the fifth', () => {
    const { picker } = setup();
    const designation = picker('Designation');
    designation.input.dispatchEvent({ type: 'focus' });
    const names = designation.menu.children.filter(x => x.tag === 'button').map(x => x.textContent);
    assert.equal(names.length, 7);
    assert.equal(names.includes('Director'), true);
});
test('Typing still filters the full option list', () => {
    const { type } = setup();
    const designation = type('Designation', 'direct');
    assert.deepEqual(designation.menu.children.filter(x => x.tag === 'button').map(x => x.textContent), ['Director']);
});
test('Changing company clears an incompatible department', () => {
    const { type, picker } = setup();
    type('Company', 'Company B');
    assert.equal(picker('Department').select.value, '');
    const department = type('Department', '');
    assert.deepEqual(department.menu.children.filter(x => x.tag === 'button').map(x => x.textContent), ['Dept B']);
});
test('Unmatched typed text cannot submit the old master value', () => {
    const { type, form } = setup();
    const branch = type('Branch', 'Unknown branch');
    assert.equal(branch.select.value, '');
    let prevented = false;
    form.dispatchEvent({ type: 'submit', preventDefault() { prevented = true; } });
    assert.equal(prevented, true);
    assert.equal(branch.input.reported, true);
});
test('Optional branch can be cleared and saved', () => {
    const { type, form } = setup();
    const branch = type('Branch', '');
    let prevented = false;
    form.dispatchEvent({ type: 'submit', preventDefault() { prevented = true; } });
    assert.equal(branch.select.value, '');
    assert.equal(prevented, false);
});
test('Blank required company blocks submission even on novalidate forms', () => {
    const { type, form } = setup();
    type('Company', '');
    let prevented = false;
    form.dispatchEvent({ type: 'submit', preventDefault() { prevented = true; } });
    assert.equal(prevented, true);
});
test('A chosen option updates both displayed text and submitted value', () => {
    const { type } = setup();
    const branch = type('Branch', 'mai');
    branch.menu.children.find(x => x.tag === 'button').onclick();
    assert.equal(branch.select.value, 'Main');
    assert.equal(branch.input.value, 'Main');
    assert.equal(branch.input.checkValidity(), true);
});
