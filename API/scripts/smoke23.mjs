// Banners: the admin schedules offers / greetings / notices with a start and an expiry, for chosen kinds of app user.
const BASE = (process.argv[2] ?? 'http://localhost:5033') + '/api/v1';
let passed = 0;
const ok = (c, m) => { if (!c) { console.error('FAIL:', m); process.exit(1); } passed++; console.log('ok', m); };
async function call(method, path, body, token) {
  const r = await fetch(BASE + path, { method, headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: 'Bearer ' + token } : {}) }, body: body ? JSON.stringify(body) : undefined });
  const text = await r.text(); let data; try { data = text ? JSON.parse(text) : null; } catch { data = text; }
  return { status: r.status, data };
}
const login = async (email, pw, staff) => (await call('POST', staff ? '/auth/staff/login' : '/auth/login', { email, password: pw })).data.accessToken;
const admin = await login('admin@stitchmate.com', 'Admin@123', true);
const tailor = await login('tailor@stitchmate.com', 'Tailor@123', true);
const agent = await login('delivery@stitchmate.com', 'Delivery@123', true);
const cust = await login('customer@stitchmate.com', 'Customer@123', false);
ok(admin && tailor && agent && cust, 'logins work');
const tag = Date.now().toString(36);
const min = m => new Date(Date.now() + m * 60000).toISOString();
const sec = s => new Date(Date.now() + s * 1000).toISOString();
const add = (b, t = admin) => call('POST', '/admin/banners', { title: 'T', message: 'M', tone: 'offer', audience: 1, startsAtUtc: min(-1), endsAtUtc: min(60), sortOrder: 0, isActive: true, ...b }, t);
const active = async t => (await call('GET', '/banners/active', null, t)).data;
const has = (list, title) => list.some(b => b.title === title);

ok((await add({ title: ' ', message: ' ' })).status === 400, 'a banner with no title, message or picture is refused');
const msgOnly = await add({ title: '', message: 'Only a message ' + Date.now() });
ok(msgOnly.status === 200 && msgOnly.data.title === '', 'the title is optional: a message alone is fine');
ok((await add({ title: 'x'.repeat(81) })).status === 400, 'a title over 80 characters is refused');
ok((await add({ endsAtUtc: min(-1), startsAtUtc: min(-5) })).status === 400, 'an expiry already in the past is refused');
ok((await add({ startsAtUtc: min(30), endsAtUtc: min(10) })).status === 400, 'an expiry before the start is refused');
ok((await add({ audience: 0 })).status === 400, 'someone must be chosen to see it');
ok((await add({ tone: 'purple' })).status === 400, 'an unknown colour is refused');
ok((await add({ title: 'x' }, cust)).status === 403 && (await call('GET', '/admin/banners', null, cust)).status === 403, 'customers cannot manage banners');
ok((await add({ title: 'x' }, tailor)).status === 403, 'tailors cannot manage banners');

const live = await add({ title: 'Diwali ' + tag, message: 'Flat 20% off stitching', tone: 'festival', audience: 1 });
ok(live.status === 200 && live.data.status === 'Live', 'a banner starting now is Live');
const later = await add({ title: 'Later ' + tag, audience: 1, startsAtUtc: min(30), endsAtUtc: min(90) });
ok(later.data.status === 'Scheduled', 'a banner starting later is Scheduled');
const shortLived = await add({ title: 'Short ' + tag, audience: 1, startsAtUtc: sec(-2), endsAtUtc: sec(4) });
const forTailors = await add({ title: 'Tailors ' + tag, audience: 2 });
const forDelivery = await add({ title: 'Delivery+Admin ' + tag, audience: 4 + 8 });
const off = await add({ title: 'Off ' + tag, audience: 15, isActive: false });
ok(off.data.status === 'Off', 'a switched-off banner is Off');

let c = await active(cust);
ok(has(c, 'Diwali ' + tag) && has(c, 'Short ' + tag), 'the customer sees the live banners');
ok(!has(c, 'Later ' + tag) && !has(c, 'Tailors ' + tag) && !has(c, 'Delivery+Admin ' + tag) && !has(c, 'Off ' + tag), 'not the scheduled, switched-off or other-audience ones');
ok(c.find(b => b.title === 'Diwali ' + tag).tone === 'festival' && c.find(b => b.title === 'Diwali ' + tag).message === 'Flat 20% off stitching' && c.find(b => b.title === 'Diwali ' + tag).endsAtUtc, 'content, colour and expiry come with it');
const t = await active(tailor), a = await active(agent), ad = await active(admin);
ok(has(t, 'Tailors ' + tag) && !has(t, 'Diwali ' + tag) && !has(t, 'Delivery+Admin ' + tag), 'the assistant tailor sees only banners meant for tailors');
ok(has(a, 'Delivery+Admin ' + tag) && !has(a, 'Tailors ' + tag), 'delivery staff see theirs');
ok(has(ad, 'Delivery+Admin ' + tag) && !has(ad, 'Diwali ' + tag), 'the admin panel shows banners meant for admin users');

await new Promise(r => setTimeout(r, 5000));
c = await active(cust);
ok(!has(c, 'Short ' + tag) && has(c, 'Diwali ' + tag), 'a banner disappears by itself once it expires');
const list = (await call('GET', '/admin/banners', null, admin)).data;
ok(list.find(b => b.title === 'Short ' + tag).status === 'Expired', 'the admin list shows it as Expired');

const upd = (id, b) => call('PUT', `/admin/banners/${id}`, { title: 'Diwali ' + tag, message: 'M', tone: 'festival', audience: 1, startsAtUtc: min(-1), endsAtUtc: min(60), sortOrder: 0, isActive: true, ...b }, admin);
ok((await upd(live.data.id, { isActive: false })).data.status === 'Off' && !has(await active(cust), 'Diwali ' + tag), 'switching a banner off hides it');
await upd(live.data.id, { isActive: true, audience: 1 | 2 });
ok(has(await active(cust), 'Diwali ' + tag) && has(await active(tailor), 'Diwali ' + tag), 'one banner can be meant for several kinds of user');
ok((await upd(later.data.id, { title: 'Later ' + tag, startsAtUtc: min(-1) })).data.status === 'Live' && has(await active(cust), 'Later ' + tag), 'moving the start earlier makes it live');
const s1 = await add({ title: 'Second ' + tag, audience: 1, sortOrder: 5 }); const s0 = await add({ title: 'First ' + tag, audience: 1, sortOrder: -5 });
c = await active(cust);
ok(c.findIndex(b => b.title === 'First ' + tag) < c.findIndex(b => b.title === 'Second ' + tag), 'banners come in the display order the admin set');
ok((await call('DELETE', `/admin/banners/${s1.data.id}`, null, admin)).status === 204 && !has(await active(cust), 'Second ' + tag), 'a banner can be deleted');
ok((await call('GET', '/banners/active')).status === 401, 'banners need a signed-in user');
for (const b of [msgOnly, live, later, shortLived, forTailors, forDelivery, off, s0]) await call('DELETE', `/admin/banners/${b.data.id}`, null, admin);
console.log(`\n${passed} checks passed`);
