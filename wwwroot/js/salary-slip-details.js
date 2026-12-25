(() => {
    const page = document.getElementById('salarySlipDetails');
    if (!page) return;
    const form = page.querySelector('#slipForm');
    const tabs = Array.from(page.querySelectorAll('[role="tab"]'));
    const panes = tabs.map(tab => document.getElementById(tab.getAttribute('aria-controls')));
    function activate(index, focus = false) {
        tabs.forEach((tab, i) => {
            tab.setAttribute('aria-selected', String(i === index));
            tab.tabIndex = i === index ? 0 : -1;
            panes[i].hidden = i !== index;
        });
        if (focus) tabs[index].focus();
    }
    tabs.forEach((tab, index) => {
        tab.addEventListener('click', () => activate(index));
        tab.addEventListener('keydown', event => {
            const keys = { ArrowRight: (index + 1) % tabs.length, ArrowLeft: (index + tabs.length - 1) % tabs.length, Home: 0, End: tabs.length - 1 };
            if (!Object.hasOwn(keys, event.key)) return;
            event.preventDefault();
            activate(keys[event.key], true);
        });
    });
    const edit = page.querySelector('[data-edit]');
    function editing(enabled) {
        edit.hidden = enabled;
        page.querySelector('[data-discard]').hidden = !enabled;
        page.querySelector('button[value="save"]').hidden = !enabled;
        page.querySelectorAll('[data-operation],[data-print]').forEach(button => button.hidden = enabled);
        form.querySelectorAll('[data-display]').forEach(node => node.hidden = enabled);
        form.querySelectorAll('[data-editor]').forEach(node => {
            node.hidden = !enabled;
            (node.querySelector('input') || node).disabled = !enabled;
        });
        activate(0);
    }
    edit?.addEventListener('click', () => { editing(true); form.querySelector('[data-editor]')?.focus(); });
    page.querySelector('[data-discard]')?.addEventListener('click', () => { form.reset(); editing(false); });
    page.querySelector('[data-print]')?.addEventListener('click', () => window.print());
    form.addEventListener('invalid', event => {
        const first = form.querySelector(':invalid');
        if (first === event.target) activate(panes.indexOf(first.closest('.slip-pane')));
    }, true);
    const prompts = {
        delete: 'Permanently delete this salary slip from ERPNext?',
        cancel: 'Cancel this submitted salary slip in ERPNext?',
        submit: 'Submit this salary slip in ERPNext? Review payroll and accounting before continuing.',
        amend: 'Create a new draft amendment linked to this cancelled slip?'
    };
    let busy = false;
    form.addEventListener('submit', event => {
        const op = event.submitter?.value;
        if (busy || !op || (op !== 'save' && !window.confirm(prompts[op]))) {
            event.preventDefault();
            return;
        }
        busy = true;
        form.setAttribute('aria-busy', 'true');
    });
    window.addEventListener('pageshow', () => { busy = false; form.removeAttribute('aria-busy'); });
})();
