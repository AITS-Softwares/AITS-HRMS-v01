(() => {
    'use strict';
    const form = document.getElementById('userLoginForm');
    if (!form) return;
    const button = document.getElementById('userLoginButton');
    const summary = form.querySelector('[data-valmsg-summary]') || form.querySelector('.validation-summary-errors');
    summary.setAttribute('role', 'alert');
    summary.setAttribute('aria-live', 'assertive');
    summary.tabIndex = -1;
    let busy = false;
    function showErrors(errors) {
        summary.replaceChildren();
        const list = document.createElement('ul');
        errors.forEach(message => { const item = document.createElement('li'); item.textContent = message; list.append(item); });
        summary.append(list);
        summary.classList.remove('validation-summary-valid');
        summary.classList.add('validation-summary-errors');
        summary.style.display = 'block';
        summary.focus();
    }
    form.addEventListener('submit', async event => {
        event.preventDefault();
        if (busy || !form.reportValidity()) return;
        busy = true;
        const original = button.innerHTML;
        button.disabled = true;
        button.textContent = 'Logging in…';
        form.setAttribute('aria-busy', 'true');
        const controller = new AbortController();
        const timeout = setTimeout(() => controller.abort(), 30000);
        try {
            const response = await fetch(form.action, {
                method: 'POST', body: new FormData(form), credentials: 'same-origin',
                headers: { Accept: 'application/json' }, signal: controller.signal
            });
            if (!(response.headers.get('content-type') || '').includes('application/json')) {
                showErrors([response.status === 400 ? 'This login form has expired. Reload the page and try again.' : 'Login could not be completed. Please try again.']);
                return;
            }
            const result = await response.json();
            if (response.ok && result.success && result.redirectUrl) {
                const destination = new URL(result.redirectUrl, window.location.href);
                if (destination.origin !== window.location.origin) throw new Error('Invalid login redirect');
                window.location.assign(destination.href);
                return;
            }
            showErrors(Array.isArray(result.errors) && result.errors.length ? result.errors : ['Login failed. Please try again.']);
        } catch (error) {
            showErrors([error.name === 'AbortError' ? 'The login request timed out. Please try again.' : 'Unable to connect. Please try again.']);
        } finally {
            clearTimeout(timeout);
            busy = false;
            button.disabled = false;
            button.innerHTML = original;
            form.removeAttribute('aria-busy');
        }
    });
})();
