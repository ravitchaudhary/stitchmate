// Email verification at sign-up and forgotten-password reset, both by a 6-digit code mailed to the customer.
// The mail server is set up through Settings > Email and points at a small SMTP server this script starts. Creates data: use a throwaway database.
const BASE = (process.argv[2] ?? 'http://localhost:5033') + '/api/v1';
let passed = 0;
const ok = (c, m) => { if (!c) { console.error('FAIL:', m); process.exit(1); } passed++; console.log('ok', m); };
async function call(method, path, body, token) {
  const r = await fetch(BASE + path, { method, headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: 'Bearer ' + token } : {}) }, body: body ? JSON.stringify(body) : undefined });
  const text = await r.text(); let data; try { data = text ? JSON.parse(text) : null; } catch { data = text; }
  return { status: r.status, data };
}
// A tiny SMTP server that keeps what it receives, so the mail really goes through the app's SMTP settings.
import net from 'node:net';
const mails = new Map();
const smtp = net.createServer(sock => {
  let data = '', inData = false, rcpt = '';
  sock.on('error', () => {});
  sock.write('220 sink ready\r\n');
  sock.on('data', chunk => {
    data += chunk.toString('latin1');
    for (;;) {
      if (inData) {
        const end = data.indexOf('\r\n.\r\n'); if (end < 0) return;
        const raw = data.slice(0, end); data = data.slice(end + 5); inData = false;
        const [head, ...rest] = raw.split('\r\n\r\n'); let body = rest.join('\r\n\r\n');
        if (/base64/i.test(head)) body = Buffer.from(body.replace(/\s/g, ''), 'base64').toString('utf8');
        else if (/quoted-printable/i.test(head)) body = body.replace(/=\r\n/g, '').replace(/=([0-9A-F]{2})/g, (_, h) => String.fromCharCode(parseInt(h, 16)));
        mails.set(rcpt.toLowerCase(), { head, body, at: Date.now() });
        sock.write('250 queued\r\n'); continue;
      }
      const nl = data.indexOf('\r\n'); if (nl < 0) return;
      const line = data.slice(0, nl); data = data.slice(nl + 2);
      if (/^EHLO|^HELO/i.test(line)) sock.write('250 sink\r\n');
      else if (/^MAIL FROM/i.test(line)) sock.write('250 ok\r\n');
      else if (/^RCPT TO/i.test(line)) { rcpt = /<([^>]+)>/.exec(line)?.[1] ?? ''; sock.write('250 ok\r\n'); }
      else if (/^DATA/i.test(line)) { inData = true; sock.write('354 go\r\n'); }
      else if (/^QUIT/i.test(line)) { sock.write('221 bye\r\n'); sock.end(); }
      else sock.write('250 ok\r\n');
    }
  });
});
await new Promise(r => smtp.listen(2526, '127.0.0.1', r));
const codeFor = async (to, since = 0) => {
  for (let i = 0; i < 20; i++) { const m = mails.get(to.toLowerCase()); if (m && m.at > since) return { code: /(\d{6})<\/p>/.exec(m.body)?.[1], subject: /Subject: (.*)/i.exec(m.head)?.[1] ?? '', body: m.body, at: m.at }; await new Promise(r => setTimeout(r, 150)); }
  return null;
};
const tag = Date.now().toString(36);
const reg = async n => call('POST', '/auth/register', { fullName: 'Mail ' + n, email: `mail${n}${tag}@test.com`, phone: '+91 9000000099', password: 'First-Pass-1', gender: 'Male' });
const login = (email, password) => call('POST', '/auth/login', { email, password });

// --- the admin fills in the mail server in Settings > Email (nothing in appsettings)
const adminTok = (await call('POST', '/auth/staff/login', { email: 'admin@stitchmate.com', password: 'Admin@123' })).data.accessToken;
const setS = values => call('PUT', '/admin/settings', { values, reason: 'Test: mail server' }, adminTok);
const mailSettings = { 'email.enabled': 'true', 'email.smtp_host': '127.0.0.1', 'email.smtp_port': '2526', 'email.smtp_ssl': 'false', 'email.smtp_user': '', 'email.smtp_password': 'S3cret-Mail-Pass', 'email.from_address': 'noreply@stitchmate.test', 'email.from_name': 'StitchMate', 'email.require_verified': 'true' };
await setS({ 'email.enabled': 'false' }); // start from a clean state
ok((await call('POST', '/admin/settings/email/test', { to: 'x@test.com' }, adminTok)).status === 400, 'a test email is refused until the mail settings are filled in and switched on');
ok((await setS({ ...mailSettings, 'email.from_address': 'not an address' })).status === 400, 'an invalid sender address is refused');
const saved = await setS(mailSettings);
const pw = saved.data.find(s => s.key === 'email.smtp_password');
ok(saved.status === 200 && pw.value === '********' && pw.kind === 'secret' && !JSON.stringify(saved.data).includes('S3cret-Mail-Pass'), 'the mail password is saved but never returned');
ok((await call('GET', '/admin/settings', null, adminTok)).data.find(s => s.key === 'email.smtp_host').value === '127.0.0.1', 'the mail server shows in Settings');
const audit = JSON.stringify((await call('GET', '/admin/audit-logs?pageSize=20', null, adminTok)).data);
ok(!audit.includes('S3cret-Mail-Pass'), 'the password is not in the audit log');
ok((await setS({ 'email.smtp_password': '********' })).status === 200, 'sending the masked value back keeps the saved password');
await new Promise(r => setTimeout(r, 21000)); // settings are cached for 20 seconds in the API
const t0 = Date.now();
ok((await call('POST', '/admin/settings/email/test', { to: 'tester@test.com' }, adminTok)).status === 204 && (await codeFor('tester@test.com', t0 - 1))?.subject.includes('test'), 'the test email goes out through the configured mail server');
ok((await call('POST', '/admin/settings/email/test', { to: 'nope' }, adminTok)).status === 400, 'the test needs a valid address');

// --- demo customer predates verification
const demo = await login('customer@stitchmate.com', 'Customer@123');
ok(demo.data.user.emailVerified === true, 'existing customers count as verified');

// --- sign-up sends a code
const a = await reg('a');
const emailA = `maila${tag}@test.com`;
ok(a.status === 200 && a.data.user.emailVerified === false, 'a new customer starts unverified but is signed in');
const m1 = await codeFor(emailA);
ok(m1.body.includes('Hi Mail a'), 'the email is addressed to the customer by name');
ok(m1 && /^\d{6}$/.test(m1.code) && /verify/i.test(m1.subject), 'a 6-digit verification code was emailed at sign-up');
const tokA = a.data.accessToken;
const order = await call('POST', '/orders', { fabricSource: 'CustomerProvided', fulfilmentType: 'ShopService', items: [] }, tokA);
ok(order.status === 403 && order.data.code === 'EMAIL_NOT_VERIFIED', 'an unverified customer cannot place an order');
ok((await call('POST', '/auth/email/send-code', null, tokA)).status === 429, 'asking for another code within a minute is refused');
ok((await call('POST', '/auth/email/verify', { code: m1.code === '000000' ? '111111' : '000000' }, tokA)).data.code === 'OTP_INVALID', 'a wrong code is refused');
ok((await call('POST', '/auth/email/verify', { code: m1.code }, tokA)).status === 204, 'the right code verifies the email');
const order2 = await call('POST', '/orders', { fabricSource: 'CustomerProvided', fulfilmentType: 'ShopService', items: [] }, tokA);
ok(order2.data.code !== 'EMAIL_NOT_VERIFIED', 'a verified customer is no longer stopped (the empty order fails for another reason)');
ok((await login(emailA, 'First-Pass-1')).data.user.emailVerified === true, 'sign-in now reports the email as verified');
ok((await call('GET', '/customers/me', null, tokA)).data.emailVerified === true, 'the profile reports it too');
ok((await call('POST', '/auth/email/verify', { code: m1.code }, tokA)).status === 204, 'verifying again is harmless');
ok((await call('POST', '/auth/email/verify', { code: '123456' })).status === 401, 'verifying needs a signed-in user');

// --- forgotten password (the sign-in limit is 20 a minute, so wait for a fresh window first)
await new Promise(r => setTimeout(r, 62000));
const b = await reg('b'); const emailB = `mailb${tag}@test.com`;
ok((await call('POST', '/auth/forgot-password', { email: `nobody${tag}@test.com` })).status === 204, 'forgot-password answers the same for an unknown email');
ok(!mails.has(`nobody${tag}@test.com`), '...and sends nothing');
ok((await call('POST', '/auth/forgot-password', { email: 'admin@stitchmate.com' })).status === 204 && !mails.has('admin@stitchmate.com'), 'staff accounts cannot use the customer reset (nothing is sent)');
const signupMail = await codeFor(emailB);
await call('POST', '/auth/forgot-password', { email: emailB });
const resetMail = await codeFor(emailB);
ok(resetMail && /reset/i.test(resetMail.subject) && resetMail.code !== signupMail.code, 'forgot-password emails a reset code');
ok((await call('POST', '/auth/forgot-password/verify', { email: emailB, code: '000001' })).data.code === 'OTP_INVALID' || resetMail.code === '000001', 'a wrong reset code is refused');
ok((await call('POST', '/auth/forgot-password/verify', { email: emailB, code: signupMail.code })).status === 400, 'the sign-up code does not work for a reset');
ok((await call('POST', '/auth/forgot-password/verify', { email: emailB, code: resetMail.code })).status === 204, 'the right reset code is accepted');
ok((await call('POST', '/auth/reset-password', { email: emailB, code: resetMail.code, newPassword: 'short' })).status === 400, 'a short new password is refused');
ok((await call('POST', '/auth/reset-password', { email: emailB, code: '999999', newPassword: 'Brand-New-Pass-2' })).status === 400, 'a wrong code cannot reset');
const rs = await call('POST', '/auth/reset-password', { email: emailB, code: resetMail.code, newPassword: 'Brand-New-Pass-2' });
ok(rs.status === 204, 'the password is changed with the right code');
ok((await login(emailB, 'First-Pass-1')).status === 401, 'the old password no longer works');
const nb = await login(emailB, 'Brand-New-Pass-2');
ok(nb.status === 200 && nb.data.user.emailVerified === true, 'the new password works, and the email counts as verified');
await new Promise(r => setTimeout(r, 62000));
ok((await call('POST', '/auth/refresh-token', { refreshToken: b.data.refreshToken })).status === 401, 'sessions from before the reset are signed out');
ok((await call('POST', '/auth/reset-password', { email: emailB, code: resetMail.code, newPassword: 'Another-Pass-3' })).data.code === 'OTP_EXPIRED', 'a code works only once');

// --- too many wrong guesses cancel the code
await new Promise(r => setTimeout(r, 62000));
const c = await reg('c'); const emailC = `mailc${tag}@test.com`;
const cm = await codeFor(emailC);
await call('POST', '/auth/forgot-password', { email: emailC }); // within a minute of sign-up: no new mail
const guess = cm.code === '111111' ? '222222' : '111111';
const tokC = c.data.accessToken;
for (let i = 0; i < 5; i++) await call('POST', '/auth/email/verify', { code: guess }, tokC);
const late = await call('POST', '/auth/email/verify', { code: cm.code }, tokC);
ok(late.status === 400 && late.data.code === 'OTP_EXPIRED', 'five wrong guesses cancel the code, even the right one then fails');
await setS({ 'email.enabled': 'false', 'email.smtp_host': '', 'email.smtp_port': '587', 'email.smtp_ssl': 'true', 'email.smtp_user': '', 'email.smtp_password': '', 'email.from_address': '', 'email.from_name': 'StitchMate', 'email.require_verified': 'true' }); // leave the database as it was
smtp.close();
console.log(`\n${passed} checks passed`);
