const test = require('node:test');
const assert = require('node:assert/strict');
const vm = require('node:vm');
const fs = require('node:fs');
const path = require('node:path');
const source = fs.readFileSync(path.join(__dirname, '../../wwwroot/js/live-filters.js'), 'utf8');

function setup(fetcher, generic = false) {
    function classes() {
        const values = new Set();
        return { add: x => values.add(x), remove: x => values.delete(x), contains: x => values.has(x),
            toggle: (x, enabled) => enabled ? values.add(x) : values.delete(x) };
    }
    const status = { textContent: '' };
    const fields = { name: { name: 'name', type: 'text', tagName: 'INPUT', value: '', selectionStart: 0, selectionEnd: 0 },
        status: { name: 'status', value: 'Active' }, sort: { name: 'sort', value: 'newest' } };
    const listeners = {};
    const form = {
        dataset: generic ? {} : { results: '#employeeResults' }, target: '', action: 'http://app.test/HR/Employee',
        classList: classes(), getAttribute: () => 'get',
        querySelector: selector => selector === '.live-filter-status' ? status : fields.name,
        querySelectorAll: () => [], elements: { namedItem: name => fields[name] },
        addEventListener: (name, fn) => { listeners[name] = fn; }
    };
    let postTouched = false;
    const post = { getAttribute: () => 'post', dataset: {}, addEventListener: () => { postTouched = true; } };
    const results = { attributes: {}, innerHTML: '', setAttribute(name, value) { this.attributes[name] = value; },
        querySelector() { return { dataset: { resultCount: '2' } }; } };
    const pending = new Map(); let timerId = 0;
    const location = { href: 'http://app.test/HR/Employee', origin: 'http://app.test', pathname: '/HR/Employee',
        replace(url) { this.replaced = url; } };
    const history = { replaceState(_, __, url) { this.url = url; } };
    const storage = new Map(); const requests = [];
    const statusLinks = ['Active', 'Inactive', 'All'].map(value => {
        const link = { href: 'http://app.test/HR/Employee?status=' + value, classList: classes(),
            addEventListener(name, handler) { this[name] = handler; } };
        link.classList.add('employee-status-tab');
        return link;
    });
    vm.runInNewContext(source, {
        document: { querySelectorAll: selector => selector === '.main-content form' ? [post, form]
                : selector.includes('.employee-status-tab') ? statusLinks : [],
            querySelector: selector => selector === '#employeeResults' ? results : null, activeElement: fields.name },
        URL, URLSearchParams, AbortController,
        FormData: class { constructor() { this.entries = Object.values(fields).map(field => [field.name, field.value]); }
            [Symbol.iterator]() { return this.entries[Symbol.iterator](); } },
        location, history,
        sessionStorage: { getItem: key => storage.get(key) ?? null, setItem: (key, value) => storage.set(key, value), removeItem: key => storage.delete(key) },
        setTimeout: (fn, delay) => { const id = ++timerId; pending.set(id, { fn, delay }); return id; },
        clearTimeout: id => pending.delete(id),
        fetch: (url, options) => { requests.push({ url, options }); return fetcher(url, options); }
    });
    function type(value, composing = false) {
        fields.name.value = value;
        listeners.input({ target: fields.name, isComposing: composing });
    }
    function flush() {
        const entry = [...pending].find(([, timer]) => timer.delay <= 300);
        if (!entry) return Promise.resolve();
        pending.delete(entry[0]); return entry[1].fn();
    }
    return { type, flush, requests, results, fields, status, form, location, history, storage, statusLinks,
        postTouched: () => postTouched, pending: () => [...pending.values()].filter(timer => timer.delay <= 300).length };
}
const response = html => ({ ok: true, redirected: false, headers: { get: () => 'true' }, text: async () => html });

test('Typing is debounced and POST forms are untouched', async () => {
    const page = setup(async () => response('matching rows'));
    page.type('a'); page.type('an'); page.type('anu');
    assert.equal(page.requests.length, 0);
    assert.equal(page.pending(), 1);
    await page.flush();
    assert.equal(page.requests.length, 1);
    assert.equal(new URL(page.requests[0].url).searchParams.get('name'), 'anu');
    assert.equal(page.postTouched(), false);
});
test('Employee searches preserve status and sort without navigating', async () => {
    const page = setup(async () => response('<section data-result-count="2">rows</section>'));
    page.type('test'); await page.flush();
    const url = new URL(page.requests[0].url);
    assert.equal(url.searchParams.get('status'), 'Active');
    assert.equal(url.searchParams.get('sort'), 'newest');
    assert.equal(page.requests[0].options.headers['X-Live-Filter'], 'employee');
    assert.equal(page.location.replaced, undefined);
    assert.equal(page.status.textContent, '2 employees');
    assert.equal(page.results.attributes['aria-busy'], 'false');
});
test('An older response cannot overwrite a newer query', async () => {
    let resolveFirst;
    const page = setup(url => new URL(url).searchParams.get('name') === 'old'
        ? new Promise(resolve => { resolveFirst = resolve; }) : Promise.resolve(response('new rows')));
    page.type('old'); const first = page.flush();
    page.type('new'); await page.flush();
    assert.equal(page.requests[0].options.signal.aborted, true);
    resolveFirst(response('old rows')); await first;
    assert.equal(page.results.innerHTML, 'new rows');
});
test('Failed requests keep existing rows and expose Apply fallback', async () => {
    const page = setup(async () => { throw new Error('offline'); });
    page.results.innerHTML = 'existing rows';
    page.type('test'); await page.flush();
    assert.equal(page.results.innerHTML, 'existing rows');
    assert.match(page.status.textContent, /failed/);
    assert.equal(page.form.classList.contains('live-filter-enabled'), false);
});
test('Redirected login HTML is never inserted into employee results', async () => {
    const page = setup(async () => ({ ...response('login page'), redirected: true }));
    page.results.innerHTML = 'existing rows'; page.type('test'); await page.flush();
    assert.equal(page.results.innerHTML, 'existing rows');
});
test('Other GET filters submit automatically and retain the focused field', async () => {
    const page = setup(async () => { throw new Error('should navigate, not fetch'); }, true);
    page.type('test'); await page.flush();
    assert.equal(new URL(page.location.replaced).searchParams.get('name'), 'test');
    assert.equal(page.requests.length, 0);
    assert.equal(JSON.parse([...page.storage.values()][0]).name, 'name');
});
test('Composition input waits until text is committed', () => {
    const page = setup(async () => response('rows'));
    page.type('text', true);
    assert.equal(page.pending(), 0);
});
test('All tab sends explicit All status and keeps the current search and sort', async () => {
    const page = setup(async () => response('all matching employees'));
    page.fields.name.value = 'Example';
    page.statusLinks[2].click({ button: 0, preventDefault() {} });
    await page.flush();
    const query = new URL(page.requests[0].url).searchParams;
    assert.equal(query.get('status'), 'All');
    assert.equal(query.get('name'), 'Example');
    assert.equal(query.get('sort'), 'newest');
    assert.equal(page.statusLinks[2].classList.contains('active'), true);
    assert.equal(page.statusLinks[0].classList.contains('active'), false);
});
