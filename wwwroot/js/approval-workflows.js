(() => {
    function payrollProcessingActionVisible(kind, snapshot) {
        if (snapshot.processingStatus === 'Queued' || snapshot.docStatus === 2) return false;
        if (snapshot.docStatus !== 1) return false;
        if (kind === 'create-slips') return !snapshot.salarySlipsCreated && snapshot.processingStatus === 'Failed';
        if (kind === 'submit-slips') return snapshot.salarySlipsCreated && !snapshot.salarySlipsSubmitted;
        if (kind === 'payout') return snapshot.salarySlipsSubmitted;
        return false;
    }
    document.querySelectorAll('.wf-panel:not([data-initialized])').forEach((panel, index) => {
        panel.dataset.initialized = 'true';
        let data, busy = false, dirty = false, selectedAction = '';
        const state = panel.querySelector('.wf-state');
        const message = panel.querySelector('.wf-message');
        const toolbar = panel.querySelector('.wf-toolbar');
        const menu = panel.querySelector('.wf-menu');
        const trigger = toolbar.querySelector('.wf-menu-trigger');
        const refresh = toolbar.querySelector('.wf-refresh');
        const actions = menu.querySelector('.wf-actions');
        const dialog = panel.querySelector('.wf-dialog');
        const actionForm = panel.querySelector('.wf-action-form');
        const note = dialog.querySelector('.wf-note');
        const confirm = dialog.querySelector('.wf-confirm');
        const dialogError = dialog.querySelector('.wf-dialog-error');
        const history = panel.querySelector('.wf-history-details');
        menu.id = 'workflow-actions-' + index;
        trigger.setAttribute('aria-controls', menu.id);
        const businessForms = () => panel.dataset.module === 'Payroll Entry' ? document.querySelectorAll('form.salary-form')
            : panel.dataset.module === 'Expense Claim' ? document.querySelectorAll('#expenseClaimForm')
            : document.querySelectorAll('#employeeEditForm');
        const showMessage = text => { message.textContent = text; message.hidden = !text; };
        const closeMenu = () => { menu.hidden = true; trigger.setAttribute('aria-expanded', 'false'); };
        const positionMenu = () => {
            const rect = trigger.getBoundingClientRect();
            menu.style.right = Math.max(8, innerWidth - rect.right) + 'px';
            menu.style.top = (rect.bottom + 5) + 'px';
            menu.style.maxHeight = Math.max(100, innerHeight - rect.bottom - 16) + 'px';
        };
        const toggleMenu = () => {
            if (!menu.hidden) { closeMenu(); return; }
            menu.hidden = false; trigger.setAttribute('aria-expanded', 'true'); positionMenu();
        };
        trigger.addEventListener('click', toggleMenu);
        document.addEventListener('mousedown', event => { if (!menu.contains(event.target) && !trigger.contains(event.target)) closeMenu(); });
        document.addEventListener('keydown', event => { if (event.key === 'Escape' && !menu.hidden) { closeMenu(); trigger.focus(); } });
        window.addEventListener('scroll', closeMenu, true);
        window.addEventListener('resize', closeMenu);
        trigger.addEventListener('keydown', event => {
            if (event.key === 'ArrowDown') { event.preventDefault(); if (menu.hidden) toggleMenu(); menu.querySelector('button:not(:disabled)')?.focus(); }
        });
        menu.addEventListener('keydown', event => {
            if (!['ArrowDown', 'ArrowUp', 'Home', 'End'].includes(event.key)) return;
            event.preventDefault();
            const buttons = [...menu.querySelectorAll('button:not(:disabled)')];
            let at = buttons.indexOf(document.activeElement);
            at = event.key === 'Home' ? 0 : event.key === 'End' ? buttons.length - 1
                : (at + (event.key === 'ArrowDown' ? 1 : -1) + buttons.length) % buttons.length;
            buttons[at]?.focus();
        });
        const openAction = action => {
            closeMenu();
            if (busy || !data) return;
            if (dirty) { showMessage('Save your changes before performing an approval action.'); return; }
            if (!/reject/i.test(action)) { applyAction(action); return; }
            selectedAction = action;
            dialog.querySelector('.wf-dialog-title').textContent = action;
            confirm.textContent = action; confirm.disabled = false;
            note.value = ''; note.required = /reject/i.test(action);
            dialogError.textContent = '';
            dialog.showModal(); note.focus();
        };
        dialog.querySelector('.wf-dialog-cancel').addEventListener('click', () => { if (!busy) dialog.close(); });
        dialog.addEventListener('cancel', event => { if (busy) event.preventDefault(); });
        dialog.addEventListener('close', () => { note.value = ''; selectedAction = ''; trigger.focus(); });
        menu.querySelector('.wf-help').addEventListener('click', () => { closeMenu(); history.open = true; history.scrollIntoView({ behavior: 'smooth', block: 'center' }); });
        const lockForms = snapshot => {
            if (!snapshot.configured) return;
            businessForms().forEach(form => {
                form.querySelectorAll('input:not([type="hidden"]),select,textarea,button[type="submit"]').forEach(control => {
                    if (control.dataset.approvedPayment === 'true') return;
                    const payrollEmployeeControl = control.matches('.payroll-employee-select,#selectAllPayrollEmployees,#keepPayrollEmployeesButton,#deletePayrollEmployeesButton');
                    if (snapshot.canSelectPayrollEmployees && payrollEmployeeControl) {
                        if (control.dataset.workflowLocked) { control.disabled = false; delete control.dataset.workflowLocked; }
                        return;
                    }
                    if (!snapshot.canEdit && !control.disabled) { control.dataset.workflowLocked = 'true'; control.disabled = true; }
                    else if (snapshot.canEdit && control.dataset.workflowLocked) { control.disabled = false; delete control.dataset.workflowLocked; }
                });
                form.querySelectorAll('[formaction*="SubmitExpenseClaim"],[formaction*="CancelExpenseClaim"],[formaction*="PayrollEntryStatus"],[formaction*="PayrollEntryCreateSalarySlips"],[formaction*="PayrollEntrySubmitSalarySlips"]').forEach(control => control.hidden = true);
                const approvalStatus = form.querySelector('#ApprovalStatus'); if (approvalStatus) approvalStatus.disabled = true;
            });
        };
        const load = async () => {
            if (busy) return;
            if (panel.dataset.module === 'Payroll Entry')
                document.querySelectorAll('.payroll-native-action').forEach(control => control.hidden = true);
            closeMenu(); busy = true; refresh.disabled = true; trigger.disabled = true; actions.replaceChildren();
            try {
                const url = new URL(panel.dataset.panelUrl, location.origin);
                url.searchParams.set('module', panel.dataset.module); url.searchParams.set('id', panel.dataset.recordId);
                const response = await fetch(url, { headers: { Accept: 'application/json' }, cache: 'no-store' });
                const result = await response.json();
                if (!response.ok) throw new Error(result.message || 'Approval status could not load.');
                data = result; state.textContent = result.configured ? result.state : 'No workflow';
                const processingMessage = result.processingStatus === 'Failed'
                    ? 'ERPNext payroll processing failed: ' + (result.processingError || 'Open ERPNext Error Log for details.')
                    : result.processingStatus === 'Queued' ? 'ERPNext payroll processing is queued. Refresh after it finishes; do not submit again.' : '';
                showMessage(processingMessage); trigger.hidden = !result.configured;
                if (panel.dataset.module === 'Payroll Entry')
                    document.querySelectorAll('.payroll-native-action').forEach(control => {
                        control.hidden = result.configured || !result.canProcess || result.processingStatus === 'Queued';
                    });
                if (!result.configured && panel.dataset.module === 'Payroll Entry')
                    state.textContent = result.docStatus === 1 ? 'Submitted' : result.docStatus === 2 ? 'Cancelled' : 'Draft';
                panel.querySelector('.wf-pending').textContent = result.pendingRoles.length ? 'Next action roles: ' + result.pendingRoles.join(', ')
                    : result.configured ? 'No further approval action is pending.' : 'No active workflow is configured for this module in ERPNext.';
                for (const action of result.actions) {
                    const button = document.createElement('button'); button.type = 'button'; button.setAttribute('role', 'menuitem'); button.textContent = action;
                    button.addEventListener('click', () => openAction(action)); actions.append(button);
                }
                const processing = panel.querySelector('.wf-payroll-processing');
                if (processing && result.canProcess && result.configured) processing.querySelectorAll('form').forEach(form => {
                    const kind = form.dataset.processingAction;
                    if (!payrollProcessingActionVisible(kind, result)) return;
                    const button = form.querySelector('button').cloneNode(true);
                    button.type = 'button';
                    button.setAttribute('role', 'menuitem');
                    button.addEventListener('click', () => {
                        closeMenu();
                        if (busy || !data?.canProcess) return;
                        if (dirty) { showMessage('Save your changes before processing payroll.'); return; }
                        button.disabled = true; trigger.disabled = true;
                        showMessage('Request sent to ERPNext. Keep this page open and do not submit again.');
                        form.requestSubmit();
                    });
                    actions.append(button);
                });
                const list = panel.querySelector('.wf-history'); list.replaceChildren();
                for (const item of result.history) {
                    const li = document.createElement('li'); const stamp = document.createElement('small');
                    li.textContent = item.text; stamp.textContent = item.at + ' · ' + item.by; li.append(stamp); list.append(li);
                }
                panel.querySelector('.wf-history-warning').textContent = result.historyWarning || (result.history.length ? '' : 'No approval history yet.');
                lockForms(result);
            } catch (error) { data = undefined; state.textContent = 'Unavailable'; showMessage(error.message); }
            finally { busy = false; refresh.disabled = false; trigger.disabled = !data; }
        };
        const applyAction = async (action, comment = '') => {
            if (busy || !data || !action) return;
            if (dirty) { dialogError.textContent = 'Save your changes before performing an approval action.'; return; }
            if (/reject/i.test(action) && !comment) { dialogError.textContent = 'Enter a reason before rejecting.'; return; }
            busy = true; confirm.disabled = true; refresh.disabled = true; trigger.disabled = true;
            const payload = new FormData(actionForm);
            payload.set('module', panel.dataset.module); payload.set('id', panel.dataset.recordId);
            payload.set('action', action); payload.set('modified', data.modified); payload.set('note', comment);
            if (panel.dataset.module === 'Payroll Entry') {
                document.querySelectorAll('.payroll-employee-select:checked').forEach(checkbox => payload.append('selectedEmployees', checkbox.value));
            }
            try {
                const response = await fetch(panel.dataset.applyUrl, { method: 'POST', body: payload, headers: { Accept: 'application/json' } });
                const result = await response.json();
                if (!response.ok) {
                    if (result.rejected) {
                        confirm.disabled = false;
                        trigger.disabled = false;
                    }
                    throw new Error(result.message || 'Approval action could not be confirmed.');
                }
                if (result.warning) { showMessage(result.warning); if (dialog.open) dialog.close(); message.scrollIntoView({ block: 'nearest' }); }
                else { location.reload(); return; }
            } catch (error) { dialogError.textContent = error.message; showMessage(error.message); if (!dialog.open) message.scrollIntoView({ block: 'nearest' }); }
            finally { busy = false; refresh.disabled = false; }
            // An uncertain result requires a status refresh before another action.
        };
        actionForm.addEventListener('submit', event => {
            event.preventDefault();
            applyAction(selectedAction, note.value.trim());
        });
        refresh.addEventListener('click', () => {
            if (panel.dataset.module !== 'Payroll Entry') return load();
            if (dirty) return showMessage('Save your changes before refreshing payroll.');
            location.reload();
        });
        const initialize = () => {
            const selectors = panel.dataset.module === 'Payroll Entry' ? ['.salary-form__head', '.salary-form__actions', 'h2']
                : panel.dataset.module === 'Expense Claim' ? ['.expense-claim-detail__header', ':scope > .d-flex', 'h4']
                : ['.employee-workflow-header, .employee-details-header', '.employee-header-file-actions, :scope > div', 'h4'];
            const header = document.querySelector(selectors[0]);
            const title = header?.querySelector(selectors[2]);
            const headerActions = header?.querySelector(selectors[1]);
            if (title) title.append(state);
            if (headerActions) headerActions.append(toolbar); else if (header) header.append(toolbar);
            document.body.append(menu);
            const form = businessForms()[0];
            if (form) form.after(panel); else document.querySelector('.employee-details-shell')?.append(panel);
            businessForms().forEach(form => {
                const isProcessingSelection = target => target?.matches?.('.payroll-employee-select,#selectAllPayrollEmployees');
                form.addEventListener('input', event => { if (event.isTrusted && !isProcessingSelection(event.target)) dirty = true; });
                form.addEventListener('change', event => { if (event.isTrusted && !isProcessingSelection(event.target)) dirty = true; });
            });
            load();
        };
        if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', initialize, { once: true }); else initialize();
    });
})();
