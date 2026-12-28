// Notification templates: admin-only, validated, and they really drive the notifications customers and tailors receive.
const BASE = (process.argv[2] ?? 'http://localhost:5033') + '/api/v1';
let passed = 0;
const ok = (c, m) => { if (!c) { console.error('✗ FAIL:', m); process.exit(1); } passed++; console.log('✓', m); };
// The customer pays before a field person is assigned: record the deposit at the counter first.
async function payFirst(orderId, token) {
  const h = { 'Content-Type': 'application/json', Authorization: 'Bearer ' + token };
  const o = await (await fetch(BASE + `/orders/${orderId}`, { headers: h })).json();
  if (o?.summary?.status !== 'AwaitingConfirmation') return;
  await fetch(BASE + `/orders/${orderId}/pay`, { method: 'POST', headers: h, body: JSON.stringify({ amount: o.depositAmount, method: 'Cash', idempotencyKey: 'pre-' + orderId }) });
}
async function call(method, path, body, token) {
  if (method === 'POST' && path === '/admin/visits/assign' && body?.orderId && token) await payFirst(body.orderId, token);
  const r = await fetch(BASE + path, { method, headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: 'Bearer ' + token } : {}) }, body: body ? JSON.stringify(body) : undefined });
  const text = await r.text(); let data; try { data = text ? JSON.parse(text) : null; } catch { data = text; }
  return { status: r.status, data };
}
const login = async (e, p, staff) => (await call('POST', staff ? '/auth/staff/login' : '/auth/login', { email: e, password: p })).data.accessToken;
const sleep = ms => new Promise(r => setTimeout(r, ms));

const admin = await login('admin@stitchmate.com', 'Admin@123', true);
const manager = await login('manager@stitchmate.com', 'Manager@123', true);
const tailorTok = await login('tailor@stitchmate.com', 'Tailor@123', true);
const cust = await login('customer@stitchmate.com', 'Customer@123', false);
const T = '/admin/notification-templates';
const list = async () => (await call('GET', T, null, admin)).data;
const one = async key => (await list()).find(t => t.key === key);
const inbox = async tok => (await call('GET', '/notifications?pageSize=100', null, tok)).data.items;
// wait for a notification whose body mentions `needle`; returns it once its delivery channels have been recorded
const waitFor = async (tok, needle, title, ms = 9000) => { for (let t = 0; t < ms; t += 300) { const n = (await inbox(tok)).find(x => x.body.includes(needle) && (!title || x.title === title) && x.channels); if (n) return n; await sleep(300); } return null; };
const absentFor = async (tok, needle, title, ms = 3500) => { await sleep(ms); return !(await inbox(tok)).some(x => x.body.includes(needle) && x.title === title); };

const shirt = (await call('GET', '/catalog/garments?gender=Male', null, cust)).data.find(g => g.code === 'M-SHIRT');
const profile = (await call('GET', '/measurement-profiles', null, cust)).data[0];
const fabric = (await call('GET', '/catalog/fabrics', null, cust)).data.find(f => f.sku === 'COT-WHT-44');
const ravi = (await call('GET', '/admin/tailors', null, admin)).data.find(t => t.fullName === 'Ravi Assistant');
let day = 3000 + Math.floor(Math.random() * 400);
const vals = { chest: 40, waist: 34, shoulder: 18, neck: 15.5, sleeve_length: 25, garment_length: 29 };
async function orderWithVisit() {
  const sub = (await call('POST', '/measurements/submit', { measurementProfileId: profile.id, garmentId: shirt.id, values: Object.entries(vals).map(([code, value]) => ({ code, value, unit: 'in' })) }, cust)).data;
  const o = (await call('POST', '/orders', { fabricSource: 'CompanyProvided', fulfilmentType: 'ShopService', items: [{ garmentId: shirt.id, measurementSetId: sub.measurementSetId, fabricVariantId: fabric.id, quantity: 1 }] }, cust)).data.summary;
  const s = new Date(Date.now() + 86400000 * day++); s.setUTCHours(9, 0, 0, 0);
  const visitId = (await call('POST', '/admin/visits/assign', { orderId: o.id, assistantTailorId: ravi.id, scheduledStartUtc: s, scheduledEndUtc: new Date(s.getTime() + 3600000) }, manager)).data.id;
  return { orderId: o.id, orderNo: o.orderNumber, visitId };
}
async function quoted() {
  const o = await orderWithVisit();
  for (const st of ['Accepted', 'Arrived', 'InProgress']) await call('POST', `/visits/${o.visitId}/status`, { status: st }, tailorTok);
  const itemId = (await call('GET', `/visits/${o.visitId}`, null, tailorTok)).data.items[0].orderItemId;
  await call('POST', `/visits/${o.visitId}/measurements/corrections`, { orderItemId: itemId, fields: [{ code: 'chest', value: 41, unit: 'in', status: 'Corrected', reason: 'Re-measured' }] }, tailorTok);
  await call('POST', `/visits/${o.visitId}/submit`, { report: 'ok' }, tailorTok);
  await call('GET', `/orders/${o.orderId}`, null, manager);
  return o;
}
const KEYS = ['quotation.ready.customer', 'visit.assigned.tailor', 'visit.scheduled.customer'];
// A previous run that failed part-way (process.exit skips the finally block) may have left templates customised: start clean.
for (const t of await list()) if (t.isCustomised) await call('DELETE', `${T}/${t.key}`, null, admin);

try {
  // ============================================================ access
  for (const [name, t] of [['order manager', manager], ['assistant tailor', tailorTok], ['customer', cust]]) {
    const c = [(await call('GET', T, null, t)).status, (await call('PUT', `${T}/quotation.ready.customer`, { title: 'Hello there', body: 'Order {order} is ready', isEnabled: true, smsEnabled: true }, t)).status, (await call('DELETE', `${T}/quotation.ready.customer`, null, t)).status, (await call('POST', `${T}/quotation.ready.customer/test`, null, t)).status];
    ok(c.every(x => x === 403), `${name}: all template endpoints are admin-only`);
  }

  // ============================================================ catalogue
  const all = await list();
  ok(all.length === 21 && all.every(t => t.key && t.name && t.title && t.body && t.defaultTitle && t.defaultBody && t.variables.length > 0 && t.isEnabled && !t.isCustomised), 'all 21 notifications are listed with their built-in wording, nothing customised yet');
  const sched = all.find(t => t.key === 'visit.scheduled.customer');
  ok(sched.smsAvailable && sched.smsText.includes('{order}') && sched.smsProviderKey === 'visit_scheduled' && all.find(t => t.key === 'visit.enroute.customer').smsAvailable === false, 'SMS availability, registered SMS text and provider key are exposed read-only');
  ok(new Set(all.map(t => t.audience)).size === 4, 'templates are grouped by audience (customer, assistant tailor, delivery person, back office)');

  // ============================================================ validation
  const put = (key, title, body, extra = {}) => call('PUT', `${T}/${key}`, { title, body, isEnabled: true, smsEnabled: true, ...extra }, admin);
  const Q = 'quotation.ready.customer';
  ok((await put(Q, 'Quote ready', 'Your quote for {amount} is ready')).status === 400, 'an unknown placeholder is refused ({amount})');
  ok((await put(Q, 'Quote ready', 'Pay ₹500 now for order {order}')).status === 400 && (await put(Q, 'Quote ready', 'Total INR 1200 for {order}')).status === 400 && (await put(Q, 'Quote ready', 'Deposit Rs. 500 for {order}')).status === 400, 'amounts are refused (push/SMS must stay free of payment data)');
  ok((await put(Q, 'Quote <b>ready</b>', 'Order {order} is ready')).status === 400, 'markup is refused (plain text only)');
  ok((await put(Q, 'x'.repeat(66), 'Order {order} is ready')).status === 400 && (await put(Q, 'Hi', 'Order {order} is ready')).status === 400 && (await put(Q, 'Quote ready', 'ok')).status === 400 && (await put(Q, 'Quote ready', 'y'.repeat(241))).status === 400, 'title and message length limits apply');
  ok((await put(Q, 'Quote ready', 'Order {order is ready')).status === 400, 'an unmatched brace is refused');
  ok((await put('nope.key', 'Hello there', 'Order {order} is ready')).status === 404, 'an unknown template is a 404');
  ok(!(await one(Q)).isCustomised, 'rejected saves changed nothing');

  // ============================================================ custom wording reaches the customer
  const before7 = (await one(Q)).sent7d;
  const saved = await put(Q, 'Quote ready ✨', 'Hi! Order {order} has a fresh quotation — tap to see it.');
  ok(saved.status === 200 && saved.data.isCustomised && saved.data.title === 'Quote ready ✨' && saved.data.defaultTitle === 'Your order amount is ready', 'custom wording saved (the default stays visible for comparison)');
  const o1 = await quoted();
  const n1 = await waitFor(cust, o1.orderNo, 'Quote ready ✨');
  ok(n1 && n1.title === 'Quote ready ✨' && n1.body === `Hi! Order ${o1.orderNo} has a fresh quotation — tap to see it.`, 'the customer receives the custom wording with the order number filled in');
  ok(n1.channels.includes('inapp') && n1.channels.includes('sms'), 'it went out in-app and by SMS (SMS is on)');
  ok((await one(Q)).sent7d >= before7 + 1, 'the template shows its 7-day send volume');

  // ============================================================ SMS off for one event
  ok((await put(Q, 'Quote ready ✨', 'Hi! Order {order} has a fresh quotation — tap to see it.', { smsEnabled: false })).status === 200, 'SMS switched off for this notification');
  const o2 = await quoted();
  const n2 = await waitFor(cust, o2.orderNo, 'Quote ready ✨');
  ok(n2 && n2.channels.includes('inapp') && !n2.channels.includes('sms'), 'the customer still gets the in-app message but no SMS');

  // ============================================================ notification off entirely
  ok((await put(Q, 'Quote ready ✨', 'Hi! Order {order} has a fresh quotation — tap to see it.', { isEnabled: false, smsEnabled: false })).status === 200, 'notification switched off');
  const o3 = await quoted();
  ok(await absentFor(cust, o3.orderNo, 'Quote ready ✨'), 'nothing is sent while it is off (the quotation itself still works)');

  // ============================================================ reset
  const reset = await call('DELETE', `${T}/${Q}`, null, admin);
  ok(reset.status === 200 && !reset.data.isCustomised && reset.data.isEnabled && reset.data.smsEnabled && reset.data.title === 'Your order amount is ready', 'reset restores the built-in wording and switches');
  const o4 = await quoted();
  const n4 = await waitFor(cust, o4.orderNo, 'Your order amount is ready');
  ok(n4 && n4.title === 'Your order amount is ready' && n4.channels.includes('sms'), 'after reset customers get the default wording and SMS again');
  ok((await put(Q, 'Your order amount is ready', 'The amount for order {order} is ready. Open the app to pay; we then send our tailor to measure.')).data.isCustomised === false, 'saving text identical to the default is not a customisation');

  // ============================================================ tailor-facing template
  const V = 'visit.assigned.tailor';
  ok((await put(V, 'Visit for you', 'Please attend order {order} on {when}.')).status === 200, 'tailor notification re-worded (uses {order} and {when})');
  const o5 = await orderWithVisit();
  const n5 = await waitFor(tailorTok, o5.orderNo, 'Visit for you');
  ok(n5 && n5.title === 'Visit for you' && /^Please attend order SM-.* on \d{2} \w{3}, \d{2}:\d{2} (AM|PM) IST\.$/.test(n5.body), 'the assistant tailor receives the new wording with order number and India-time slot');
  const dd = JSON.parse(n5.dataJson);
  ok(dd.visitId === o5.visitId && dd.type === 'VisitAssigned', 'deep-link data is unaffected by re-wording');

  // ============================================================ test send
  const S = 'visit.scheduled.customer';
  const sentBefore = (await one(S)).sent7d;
  const t = await call('POST', `${T}/${S}/test`, null, admin);
  ok(t.status === 200 && t.data.title === '[Test] Tailor visit scheduled' && t.data.body.includes('26 Nov, 10:30 AM IST'), 'a test renders the template with sample values');
  const tn = await waitFor(admin, '26 Nov, 10:30 AM IST', '[Test] Tailor visit scheduled');
  ok(tn && tn.title.startsWith('[Test]'), 'and arrives in the admin’s own inbox only');
  ok((await one(S)).sent7d === sentBefore, 'test messages are not counted in the volume figures');
  ok((await call('POST', `${T}/nope.key/test`, null, admin)).status === 404, 'testing an unknown template is a 404');

  // ============================================================ audit
  const au = (await call('GET', '/admin/audit-logs?entity=NotificationTemplate&pageSize=100', null, admin)).data;
  ok(au.total >= 6 && ['Created', 'Updated', 'Deleted'].every(a => au.items.some(x => x.action === a)), 'template changes are audited (created, updated, deleted/reset)');
  const upd = au.items.find(x => x.action === 'Updated');
  const det = (await call('GET', `/admin/audit-logs/${upd.id}`, null, admin)).data;
  ok(det.changes.some(c => c.field === 'IsEnabled' || c.field === 'SmsEnabled' || c.field === 'Title' || c.field === 'Body') && upd.userName === 'Aarav Admin', 'each entry records who changed which field, old to new');
  ok((await call('GET', '/admin/audit-logs?category=settings&pageSize=100', null, admin)).data.items.some(x => x.entityName === 'NotificationTemplate'), 'the "Settings" audit category includes template changes');
} finally {
  for (const k of KEYS) await call('DELETE', `${T}/${k}`, null, admin);
  const left = (await list()).filter(t => t.isCustomised).length;
  console.log(left === 0 ? '(templates restored to defaults)' : `!! ${left} templates still customised`);
}
console.log(`\nAll ${passed} checks passed.`);
