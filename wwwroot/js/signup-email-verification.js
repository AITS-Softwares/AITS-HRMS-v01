(() => {
    const form = document.getElementById('signup-form');
    if (!form) return;
    const email = document.getElementById('OfficialEmail');
    const status = document.getElementById('email-status');
    const panel = document.getElementById('otp-panel');
    const code = document.getElementById('otp-code');
    const create = document.getElementById('create-company');
    const help = document.getElementById('create-help');
    const send = document.getElementById('send-code');
    const verify = document.getElementById('verify-code');
    const resend = document.getElementById('resend-code');
    let verifiedEmail = (form.dataset.verifiedEmail || '').toLowerCase();
    let verifiedUntil = Date.parse(form.dataset.verifiedUntil || '');
    let timer;

    const token = () => form.querySelector('input[name="__RequestVerificationToken"]')?.value || '';
    const setVerified = value => {
        verifiedEmail = value ? email.value.trim().toLowerCase() : '';
        create.disabled = !value;
        help.textContent = value ? 'Email verified. Your trial starts after this form is submitted.' : 'Verify your email before creating the company.';
        status.textContent = value ? 'Verified' : '';
        status.classList.toggle('verified', value);
        panel.classList.toggle('hidden', value);
    };
    const post = async (url, values) => {
        const body = new FormData();
        body.append('__RequestVerificationToken', token());
        Object.entries(values).forEach(([key, value]) => body.append(key, value));
        const response = await fetch(url, { method: 'POST', body, credentials: 'same-origin', headers: { 'Accept': 'application/json' } });
        return await response.json();
    };
    const cooldown = seconds => {
        clearInterval(timer); let remaining = seconds; resend.disabled = true; send.disabled = true;
        const tick = () => { resend.textContent = remaining > 0 ? `Resend (${remaining}s)` : 'Resend'; if (remaining-- <= 0) { clearInterval(timer); resend.disabled = false; send.disabled = false; } };
        tick(); timer = setInterval(tick, 1000);
    };
    const sendCode = async () => {
        setVerified(false); status.textContent = 'Sending code…';
        try { const result = await post(form.dataset.sendUrl, { Email: email.value.trim() }); status.textContent = result.message; if (result.success) { panel.classList.remove('hidden'); cooldown(result.resendAfterSeconds || 60); code.focus(); } else if (result.resendAfterSeconds) cooldown(result.resendAfterSeconds); }
        catch { status.textContent = 'Verification service is unavailable. Please retry.'; }
    };
    send.addEventListener('click', sendCode); resend.addEventListener('click', sendCode);
    verify.addEventListener('click', async () => {
        status.textContent = 'Checking code…';
        try { const result = await post(form.dataset.verifyUrl, { Email: email.value.trim(), Code: code.value.trim() }); status.textContent = result.message; if (result.success && result.verified) setVerified(true); }
        catch { status.textContent = 'Verification service is unavailable. Please retry.'; }
    });
    email.addEventListener('input', () => { if (email.value.trim().toLowerCase() !== verifiedEmail) setVerified(false); });
    form.addEventListener('submit', event => { if (create.disabled) { event.preventDefault(); status.textContent = 'Verify this email before creating the company.'; } });
    setVerified(verifiedEmail && verifiedEmail === email.value.trim().toLowerCase() && Number.isFinite(verifiedUntil) && verifiedUntil > Date.now());
})();
