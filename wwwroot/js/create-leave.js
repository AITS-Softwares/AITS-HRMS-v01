(() => {
    const page = document.querySelector('.leave-create-page');
    if (!page) return;
    let closeCurrent;
    page.querySelectorAll('select.form-select').forEach(select => {
        if (select.disabled) return;
        const options = [...select.options].filter(option => option.value && !option.disabled);
        const shell = document.createElement('div');
        shell.className = 'leave-picker';
        select.before(shell);
        shell.append(select);
        const input = document.createElement('input');
        input.type = 'text';
        input.id = select.id + '-search';
        input.className = 'form-control';
        input.autocomplete = 'off';
        input.placeholder = select.options[0]?.value ? 'Select an option' : select.options[0]?.text || 'Select an option';
        input.required = select.required;
        select.required = false;
        select.classList.add('leave-picker-native');
        select.tabIndex = -1;
        select.setAttribute('aria-hidden', 'true');
        const label = select.closest('.col-md-6')?.querySelector('.form-label');
        if (label) label.htmlFor = input.id;
        const menu = document.createElement('div');
        menu.id = input.id + '-options';
        menu.className = 'leave-picker-menu';
        menu.hidden = true;
        menu.setAttribute('role', 'listbox');
        menu.setAttribute('aria-label', label?.textContent || 'Options');
        input.setAttribute('role', 'combobox');
        input.setAttribute('aria-autocomplete', 'list');
        input.setAttribute('aria-expanded', 'false');
        input.setAttribute('aria-controls', menu.id);
        const toggle = document.createElement('button');
        toggle.type = 'button';
        toggle.tabIndex = -1;
        toggle.className = 'leave-picker-toggle';
        toggle.setAttribute('aria-label', 'Show ' + (label?.textContent || 'options'));
        toggle.innerHTML = '<i class="fa-solid fa-chevron-down" aria-hidden="true"></i>';
        shell.append(input, toggle, menu);
        let matches = [], active = -1;
        const sync = () => { input.value = select.value ? select.selectedOptions[0]?.text || '' : ''; input.setCustomValidity(''); };
        const close = () => {
            menu.hidden = true;
            shell.classList.remove('is-open');
            input.setAttribute('aria-expanded', 'false');
            input.removeAttribute('aria-activedescendant');
            if (closeCurrent === close) closeCurrent = undefined;
        };
        const choose = option => {
            select.value = option.value;
            select.dispatchEvent(new Event('change', { bubbles: true }));
            sync();
            close();
        };
        const highlight = index => {
            active = index;
            [...menu.querySelectorAll('[role="option"]')].forEach((button, i) => {
                button.classList.toggle('is-highlighted', i === index);
                if (i === index) { input.setAttribute('aria-activedescendant', button.id); button.scrollIntoView({ block: 'nearest' }); }
            });
        };
        const open = (query = '') => {
            if (closeCurrent && closeCurrent !== close) closeCurrent();
            closeCurrent = close;
            matches = options.filter(option => option.text.toLowerCase().includes(query.trim().toLowerCase()));
            active = -1;
            input.removeAttribute('aria-activedescendant');
            menu.replaceChildren();
            matches.forEach((option, index) => {
                const button = document.createElement('button');
                button.type = 'button';
                button.tabIndex = -1;
                button.id = menu.id + '-' + index;
                button.className = 'leave-picker-option';
                button.textContent = option.text;
                button.setAttribute('role', 'option');
                button.setAttribute('aria-selected', String(select.value === option.value));
                button.addEventListener('mousedown', event => event.preventDefault());
                button.addEventListener('click', () => choose(option));
                button.addEventListener('mousemove', () => highlight(index));
                menu.append(button);
            });
            if (!matches.length) {
                const empty = document.createElement('div');
                empty.className = 'leave-picker-empty';
                empty.textContent = 'No matching options';
                menu.append(empty);
            }
            menu.hidden = false;
            shell.classList.add('is-open');
            input.setAttribute('aria-expanded', 'true');
        };
        input.addEventListener('focus', () => open());
        input.addEventListener('click', () => { if (menu.hidden) open(); });
        input.addEventListener('input', () => {
            select.value = '';
            input.setCustomValidity(input.value ? 'Select an option from the list.' : '');
            open(input.value);
        });
        input.addEventListener('blur', close);
        input.addEventListener('keydown', event => {
            if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
                event.preventDefault();
                if (menu.hidden) open();
                if (matches.length) highlight(active < 0 ? (event.key === 'ArrowDown' ? 0 : matches.length - 1) : (active + (event.key === 'ArrowDown' ? 1 : -1) + matches.length) % matches.length);
            } else if (event.key === 'Enter' && !menu.hidden) {
                event.preventDefault();
                if (active >= 0) choose(matches[active]);
                else if (matches.length === 1) choose(matches[0]);
            } else if (event.key === 'Escape') { event.preventDefault(); sync(); close(); }
        });
        toggle.addEventListener('mousedown', event => event.preventDefault());
        toggle.addEventListener('click', () => { if (menu.hidden) { input.focus(); open(); } else close(); });
        select.addEventListener('change', sync);
        document.addEventListener('mousedown', event => { if (!shell.contains(event.target)) close(); });
        sync();
    });
})();
