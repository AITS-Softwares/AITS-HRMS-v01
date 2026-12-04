(function () {
    'use strict';
    const root = document.querySelector('[data-app-search]');
    if (!root) return;
    const input = root.querySelector('input');
    const panel = root.querySelector('.app-search-panel');
    const list = root.querySelector('ul');
    const status = root.querySelector('[role="status"]');
    let pages = null, loading = null, selected = -1;

    function close() {
        panel.hidden = true;
        input.setAttribute('aria-expanded', 'false');
        input.removeAttribute('aria-activedescendant');
        selected = -1;
    }
    function highlight(index) {
        const links = Array.from(list.querySelectorAll('a'));
        selected = links.length ? (index + links.length) % links.length : -1;
        links.forEach((link, i) => {
            link.classList.toggle('is-selected', i === selected);
            link.setAttribute('aria-selected', String(i === selected));
        });
        if (selected >= 0) {
            input.setAttribute('aria-activedescendant', links[selected].id);
            links[selected].scrollIntoView({ block: 'nearest' });
        }
    }
    function draw() {
        const query = input.value.trim().toLowerCase();
        const words = query.split(/\s+/).filter(Boolean);
        const results = pages.filter(page => words.every(word => (page.title + ' ' + page.section).toLowerCase().includes(word)))
            .sort((a, b) => Number(b.title.toLowerCase().startsWith(query)) - Number(a.title.toLowerCase().startsWith(query))
                || a.title.localeCompare(b.title)).slice(0, 15);
        list.replaceChildren();
        selected = -1;
        input.removeAttribute('aria-activedescendant');
        results.forEach((page, index) => {
            const item = document.createElement('li');
            const link = document.createElement('a');
            link.href = page.url;
            link.id = 'app-search-result-' + index;
            link.setAttribute('role', 'option');
            link.tabIndex = -1;
            const title = document.createElement('span'); title.textContent = page.title;
            const section = document.createElement('small'); section.textContent = page.section;
            link.append(title, section); item.append(link); list.append(item);
        });
        status.textContent = results.length ? (query ? 'Pages and modules' : 'Start typing to find a page or module') : 'No matching pages found.';
    }
    async function open() {
        panel.hidden = false;
        input.setAttribute('aria-expanded', 'true');
        if (pages) { draw(); return; }
        status.textContent = 'Loading pages…';
        try {
            loading ??= fetch(root.dataset.source, { headers: { Accept: 'application/json' }, cache: 'no-store' })
                .then(response => { if (!response.ok) throw new Error(response.status === 401 ? 'Sign in to search the app.' : 'Search is unavailable. Try again.'); return response.json(); });
            pages = await loading;
            // A slow response must not reopen a dismissed search panel.
            if (!panel.hidden) draw();
        } catch (error) { loading = null; status.textContent = error.message; }
    }
    input.addEventListener('focus', open);
    input.addEventListener('input', open);
    input.addEventListener('keydown', function (event) {
        if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
            event.preventDefault();
            if (panel.hidden) open();
            highlight(selected + (event.key === 'ArrowDown' ? 1 : -1));
        } else if (event.key === 'Enter') {
            if (!panel.hidden) { event.preventDefault(); list.querySelectorAll('a')[selected >= 0 ? selected : 0]?.click(); }
        } else if (event.key === 'Escape') { close(); }
    });
    root.addEventListener('focusout', event => { if (!root.contains(event.relatedTarget)) close(); });
    document.addEventListener('click', event => { if (!root.contains(event.target)) close(); });
    document.addEventListener('keydown', function (event) {
        if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'g') {
            event.preventDefault(); input.focus(); input.select(); open();
        }
    });
}());
