document.addEventListener('click', event => {
    const button = event.target.closest('[data-password-target]');
    if (!button) return;
    const input = document.getElementById(button.dataset.passwordTarget);
    if (!input) return;
    const show = input.type === 'password';
    input.type = show ? 'text' : 'password';
    button.setAttribute('aria-pressed', String(show));
    button.setAttribute('aria-label', show ? 'Hide password' : 'Show password');
    button.querySelector('i').className = show ? 'fas fa-eye-slash' : 'fas fa-eye';
});
