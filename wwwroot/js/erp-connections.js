(() => {
    const normalized = value => value.replace(/[^a-z0-9]/gi, '').toLowerCase();
    const request = async url => {
        const response = await fetch(url, { headers: { Accept: 'application/json' }, cache: 'no-store' });
        const data = await response.json();
        if (!response.ok) throw new Error(data.message || 'ERPNext connections could not load.');
        return data;
    };
    const initialize = async () => {
        const query = new URLSearchParams(location.search);
        if (query.has('connectionsFrom') && query.has('connectionType')) {
            try {
                const url = new URL('/Connections/Prefill', location.origin);
                url.searchParams.set('token', query.get('connectionsFrom')); url.searchParams.set('type', query.get('connectionType'));
                const data = await request(url);
                for (const [name, value] of Object.entries(data.values)) {
                    const input = [...document.querySelectorAll('form input[name],form select[name],form textarea[name]')]
                        .find(field => normalized(field.name.split('.').pop()) === normalized(name) && field.type !== 'hidden');
                    if (!input || input.disabled || !value) continue;
                    if (input.tagName === 'SELECT' && ![...input.options].some(option => option.value === value)) input.add(new Option(value, value));
                    input.value = value;
                    input.dispatchEvent(new Event('input', { bubbles: true })); input.dispatchEvent(new Event('change', { bubbles: true }));
                    const picker = input.parentElement?.querySelector('input:not([name])');
                    if (picker && input.tagName === 'SELECT') picker.value = input.selectedOptions[0]?.text || value;
                }
            } catch (error) {
                const warning = document.createElement('p'); warning.className = 'alert alert-warning'; warning.textContent = error.message;
                document.querySelector('.main-content')?.prepend(warning);
            }
        }
        document.querySelectorAll('.erp-connections').forEach(async root => {
            let loaded = false, busy = false;
            const message = root.querySelector('.connections-message');
            const groups = root.querySelector('.connections-groups');
            const endpoint = (path, extra = {}) => {
                const url = new URL(path, location.origin); url.searchParams.set('token', root.dataset.token);
                for (const [key, value] of Object.entries(extra)) url.searchParams.set(key, value);
                return url;
            };
            const renderActivity = data => {
                const section = root.querySelector('.connections-activity');
                if (!data.activity || typeof data.activity !== 'object') { section.hidden = true; return; }
                const points = new Map();
                for (const [timestamp, count] of Object.entries(data.activity)) {
                    const number = Number(timestamp);
                    const date = Number.isFinite(number) ? new Date(number < 1e12 ? number * 1000 : number) : new Date(timestamp);
                    if (!Number.isNaN(date.getTime())) points.set([date.getFullYear(), date.getMonth(), date.getDate()].join('-'), Number(count) || 0);
                }
                const grid = root.querySelector('.connections-heatmap'); grid.replaceChildren();
                const today = new Date(); today.setHours(0, 0, 0, 0);
                const start = new Date(today); start.setDate(start.getDate() - 364);
                for (let day = 0; day < 365; day++) {
                    const date = new Date(start); date.setDate(date.getDate() + day);
                    const count = points.get([date.getFullYear(), date.getMonth(), date.getDate()].join('-')) || 0;
                    const square = document.createElement('span'); square.dataset.level = String(Math.min(4, count));
                    square.title = date.toLocaleDateString() + ': ' + count; square.setAttribute('aria-label', square.title); grid.append(square);
                }
                root.querySelector('.connections-activity-caption').textContent = data.activityLabel
                    ? data.activityLabel.replace(/<[^>]*>/g, '') : root.dataset.doctype === 'Employee' ? 'Attendance activity for this employee over the last year.' : 'Record activity over the last year.';
                section.hidden = false;
            };
            const load = async (refresh = false) => {
                if (busy || loaded && !refresh) return;
                busy = true; message.textContent = 'Loading connections from ERPNext...';
                root.querySelector('.connections-refresh').disabled = true;
                try {
                    const data = await request(endpoint(root.dataset.loadUrl, { refresh })); groups.replaceChildren();
                    for (const group of data.groups) {
                        const section = document.createElement('section'); section.className = 'connections-group';
                        const heading = document.createElement('h3');
                        const icons = { attendance: 'fa-calendar-check', leave: 'fa-calendar-days', lifecycle: 'fa-user-group', 'employee exit': 'fa-person-walking-arrow-right', shift: 'fa-clock', expense: 'fa-receipt', benefit: 'fa-hand-holding-heart', payroll: 'fa-wallet', training: 'fa-graduation-cap', evaluation: 'fa-chart-line', payment: 'fa-credit-card', reference: 'fa-link' };
                        const icon = document.createElement('i'); icon.className = 'fa-solid ' + (icons[(group.label || '').toLowerCase()] || 'fa-folder-open'); icon.setAttribute('aria-hidden', 'true');
                        const title = document.createElement('span'); title.textContent = group.label || 'Related Records'; heading.append(icon, title); section.append(heading);
                        for (const item of group.items) {
                            const row = document.createElement('div'); row.className = 'connections-link-row';
                            const button = document.createElement('a'); button.href = item.listUrl; button.className = 'connections-link';
                            const text = document.createElement('span'); text.textContent = item.doctype; button.append(text);
                            if (Number(item.count) > 0) { const badge = document.createElement('span'); badge.className = 'connections-count'; badge.textContent = item.count; badge.title = item.count + ' linked records'; button.append(badge); }
                            if (Number(item.openCount) > 0) { const badge = document.createElement('span'); badge.className = 'connections-open-count'; badge.textContent = item.openCount + ' open'; button.append(badge); }
                            const arrow = document.createElement('i'); arrow.className = 'fa-solid fa-arrow-right connections-row-arrow'; arrow.setAttribute('aria-hidden', 'true'); button.append(arrow);
                            row.append(button);
                            section.append(row);
                        }
                        groups.append(section);
                    }
                    renderActivity(data); message.textContent = data.warning || (data.groups.length ? '' : 'No connected forms are available in this app.'); loaded = true;
                } catch (error) { message.textContent = error.message; }
                finally { busy = false; root.querySelector('.connections-refresh').disabled = false; }
            };
            root.querySelector('.connections-refresh').addEventListener('click', () => load(true));
            try { const data = await request(endpoint(root.dataset.loadUrl, { discover: true })); if (!data.applicable) { root.remove(); return; } }
            catch (error) { if (root.dataset.baseline !== 'true') { root.remove(); return; } message.textContent = error.message; }
            const employeeTabs = document.querySelector('.employee-tabs');
            if (employeeTabs) {
                const tab = document.createElement('button'); tab.type = 'button'; tab.textContent = 'Connections'; tab.dataset.employeeTab = 'connections'; employeeTabs.append(tab);
                const pane = document.createElement('div'); pane.className = 'employee-pane'; pane.dataset.employeePane = 'connections'; pane.style.display = 'none';
                employeeTabs.parentElement.append(pane); pane.append(root); root.hidden = false;
                tab.addEventListener('click', event => {
                    event.preventDefault();
                    document.querySelectorAll('[data-employee-tab]').forEach(button => button.classList.toggle('active', button === tab));
                    document.querySelectorAll('[data-employee-pane]').forEach(item => { item.classList.toggle('active', item === pane); item.style.display = item === pane ? 'block' : 'none'; });
                    load();
                });
            } else {
                const nav = document.querySelector('.nav-tabs:has([data-bs-toggle="tab"])'), content = document.querySelector('.tab-content');
                if (nav && content && window.bootstrap?.Tab) {
                    const id = 'erpConnectionsPane'; const li = document.createElement('li'); li.className = 'nav-item';
                    const tab = document.createElement('button'); tab.type = 'button'; tab.className = 'nav-link'; tab.textContent = 'Connections';
                    tab.setAttribute('role', 'tab'); tab.dataset.bsToggle = 'tab'; tab.dataset.bsTarget = '#' + id; li.append(tab); nav.append(li);
                    const pane = document.createElement('div'); pane.className = 'tab-pane fade'; pane.id = id; pane.setAttribute('role', 'tabpanel'); content.append(pane); pane.append(root); root.hidden = false;
                    tab.addEventListener('shown.bs.tab', () => load());
                } else {
                    const main = document.querySelector('.main-content'); if (!main) return;
                    const details = document.createElement('div'); details.className = 'connections-details-view';
                    [...main.childNodes].forEach(node => { if (node !== root && !['SCRIPT', 'STYLE', 'LINK'].includes(node.nodeName)) details.append(node); });
                    const bar = document.createElement('div'); bar.className = 'connections-switch'; bar.setAttribute('role', 'tablist');
                    const detailTab = document.createElement('button'), connectionTab = document.createElement('button');
                    detailTab.type = connectionTab.type = 'button'; detailTab.textContent = 'Details'; connectionTab.textContent = 'Connections'; detailTab.className = 'active';
                    detailTab.setAttribute('role', 'tab'); connectionTab.setAttribute('role', 'tab'); detailTab.setAttribute('aria-selected', 'true'); connectionTab.setAttribute('aria-selected', 'false');
                    const reference = document.createElement('small'); reference.textContent = root.dataset.doctype + ' / ' + root.dataset.name;
                    bar.append(detailTab, connectionTab, reference); main.prepend(bar, details); main.append(root);
                    const show = connections => {
                        details.hidden = connections; root.hidden = !connections; detailTab.classList.toggle('active', !connections); connectionTab.classList.toggle('active', connections);
                        detailTab.setAttribute('aria-selected', String(!connections)); connectionTab.setAttribute('aria-selected', String(connections)); if (connections) load();
                    };
                    detailTab.addEventListener('click', () => show(false)); connectionTab.addEventListener('click', () => show(true));
                }
            }
        });
    };
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', initialize, { once: true }); else initialize();
})();
