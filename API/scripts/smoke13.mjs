// Order management: the order board, next steps, rush and promised dates, staff notes, activity and export — with permissions and money gating.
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
  const buf = Buffer.from(await r.arrayBuffer()); const text = buf.toString('utf8');
  let data; try { data = text ? JSON.parse(text) : null; } catch { data = text; }
  return { status: r.status, data, headers: r.headers, buf, text };
}
const login = async (e, p, staff) => (await call('POST', staff ? '/auth/staff/login' : '/auth/login', { email: e, password: p })).data.accessToken;
const admin = await login('admin@stitchmate.com', 'Admin@123', true);
const manager = await login('manager@stitchmate.com', 'Manager@123', true);
const sup = await login('supervisor@stitchmate.com', 'Super@123', true);
const inv = await login('inventory@stitchmate.com', 'Stock@123', true);
const prod = await login('production@stitchmate.com', 'Prod@123', true);
const qc = await login('quality@stitchmate.com', 'Quality@123', true);
const tailor = await login('tailor@stitchmate.com', 'Tailor@123', true);
const cust = await login('customer@stitchmate.com', 'Customer@123', false);
const O = '/admin/orders';
const istDay = (d = new Date()) => new Date(d.getTime() + 330 * 60000).toISOString().slice(0, 10);
const addDays = (day, n) => { const d = new Date(`${day}T00:00:00Z`); d.setUTCDate(d.getUTCDate() + n); return d.toISOString().slice(0, 10); };
const today = istDay();
const list = async (qs = '', t = admin) => (await call('GET', `${O}?${qs}`, null, t)).data;
const roleOf = async n => (await call('GET', '/admin/access/roles', null, admin)).data.roles.find(r => r.role === n);
const access = (role, perms) => call('PUT', `/admin/access/roles/${role}`, { permissions: perms, reason: 'Smoke test' }, admin);

const shirt = (await call('GET', '/catalog/garments?gender=Male', null, cust)).data.find(g => g.code === 'M-SHIRT');
const profile = (await call('GET', '/measurement-profiles', null, cust)).data[0];
const fabric = (await call('GET', '/catalog/fabrics', null, cust)).data.find(f => f.sku === 'COT-WHT-44');
const ravi = (await call('GET', '/admin/tailors', null, admin)).data.find(t => t.fullName === 'Ravi Assistant');
const vals = { chest: 40, waist: 34, shoulder: 18, neck: 15.5, sleeve_length: 25, garment_length: 29 };
let day = 3500 + Math.floor(Math.random() * 400);
async function place() {
  const sub = (await call('POST', '/measurements/submit', { measurementProfileId: profile.id, garmentId: shirt.id, values: Object.entries(vals).map(([code, value]) => ({ code, value, unit: 'in' })) }, cust)).data;
  return (await call('POST', '/orders', { fabricSource: 'CompanyProvided', fulfilmentType: 'ShopService', items: [{ garmentId: shirt.id, measurementSetId: sub.measurementSetId, fabricVariantId: fabric.id, quantity: 1 }] }, cust)).data.summary;
}
async function confirmed() {
  const o = await place();
  const s = new Date(Date.now() + 86400000 * day++); s.setUTCHours(9, 0, 0, 0);
  const visitId = (await call('POST', '/admin/visits/assign', { orderId: o.id, assistantTailorId: ravi.id, scheduledStartUtc: s, scheduledEndUtc: new Date(s.getTime() + 3600000) }, manager)).data.id;
  for (const st of ['Accepted', 'Arrived', 'InProgress']) await call('POST', `/visits/${visitId}/status`, { status: st }, tailor);
  const itemId = (await call('GET', `/visits/${visitId}`, null, tailor)).data.items[0].orderItemId;
  await call('POST', `/visits/${visitId}/measurements/corrections`, { orderItemId: itemId, fields: [{ code: 'chest', value: 41, unit: 'in', status: 'Corrected', reason: 'Re-measured' }] }, tailor);
  await call('POST', `/visits/${visitId}/submit`, { report: 'ok' }, tailor);
  await call('GET', `/orders/${o.id}`, null, manager);
  await call('GET', `/orders/${o.id}`, null, cust);
  const d = (await call('GET', `/orders/${o.id}`, null, manager)).data;
  await call('POST', `/orders/${o.id}/pay`, { amount: d.depositAmount, method: 'Cash', idempotencyKey: crypto.randomUUID() }, manager);
  return { ...o, visitId };
}
const createdIds = [];
try {
  // ============================================================ who can open the board
  for (const [n, t] of [['admin', admin], ['order manager', manager], ['supervisor', sup], ['inventory', inv], ['production tailor', prod], ['quality checker', qc]])
    ok((await call('GET', O, null, t)).status === 200, `${n} can open the order board`);
  for (const [n, t] of [['assistant tailor', tailor], ['customer', cust]]) ok([401, 403].includes((await call('GET', O, null, t)).status), `${n} cannot`);
  ok((await call('GET', O)).status === 401, 'signed-out callers are refused');

  // ============================================================ the board
  const all = await list();
  ok(all.items.length > 0 && all.page === 1 && all.pageSize === 15 && all.total >= all.items.length, 'the board is paged');
  const r0 = all.items[0];
  ok(['id', 'orderNumber', 'customerId', 'customerName', 'status', 'stage', 'items', 'garments', 'fabricSource', 'fulfilmentType', 'total', 'paid', 'balance', 'createdAtUtc', 'ageDays', 'promisedAtUtc', 'isRush', 'next', 'flags', 'lastChangeUtc'].every(k => k in r0), 'rows carry what staff need to decide what to do');
  const counts = (await call('GET', `${O}/counts`, null, admin)).data;
  ok(Object.values(counts.stages).reduce((a, b) => a + b, 0) === all.total, 'stage counts add up to every order on the board');
  for (const k of ['verification', 'production', 'delivery']) ok((await list(`stage=${k}&pageSize=5`)).total === counts.stages[k], `the "${k}" stage count matches its filter`);
  ok((await list('stage=open&pageSize=5')).total === all.total - counts.stages.done - counts.stages.cancelled, '"open" excludes completed and cancelled orders');
  ok((await list('status=Confirmed&pageSize=5')).items.every(x => x.status === 'Confirmed'), 'an exact status filter');
  ok((await list('stage=nonsense&pageSize=5')).total === all.total, 'an unknown stage is ignored rather than breaking the page');

  // ============================================================ money gating
  const mm = await list('', manager), im = await list('', inv);
  ok(mm.money === true && mm.items.some(x => x.total !== null), 'an order manager sees prices');
  ok(im.money === false && im.items.every(x => x.total === null && x.paid === null && x.balance === null), 'inventory staff see orders without any prices');
  ok((await call('GET', `${O}?sort=value`, null, inv)).status === 200, 'sorting by value falls back safely without the money permission');
  const mr = (await call('GET', `${O}/counts`, null, inv)).data;
  ok(mr.open >= 0 && !JSON.stringify(mr).includes('amount'), 'counts carry no money');

  // ============================================================ a new order
  const o1 = await place();
  ok(!!o1?.id, 'a customer places an order');
  const row = (await list(`q=${o1.orderNumber}`)).items[0];
  ok(row && row.id === o1.id && row.status === 'AwaitingConfirmation' && row.stage === 'quotation', 'it is on the board, awaiting payment');
  ok(row.next === 'Waiting for the customer to pay (or record a payment)' && row.promisedAtUtc === null && row.flags.length === 1 && row.flags[0] === 'Deposit due', 'with its next step spelled out, no promised date yet and the deposit flag');
  ok(row.garments.includes('Shirt') && row.items === 1 && row.ageDays === 0, 'and its garments and age');
  ok((await list(`q=${encodeURIComponent(row.customerName)}&pageSize=100`)).items.some(x => x.id === o1.id), 'found by customer name');
  ok((await list('q=customer@stitchmate.com&pageSize=100')).items.some(x => x.id === o1.id), 'found by customer email');
  ok((await list(`from=${today}&to=${today}&pageSize=100`)).items.some(x => x.id === o1.id), 'found by created date (India day)');
  ok(!(await list(`from=${addDays(today, 1)}&pageSize=100`)).items.some(x => x.id === o1.id) && !(await list(`to=${addDays(today, -1)}&pageSize=100`)).items.some(x => x.id === o1.id), 'and excluded by dates that do not include it');
  ok((await list(`payment=unpaid&q=${o1.orderNumber}`)).total === 1 && (await list(`payment=paid&q=${o1.orderNumber}`)).total === 0, 'payment-state filter: unpaid yes, paid no');
  ok((await list(`fulfilment=ShopService&fabric=CompanyProvided&q=${o1.orderNumber}`)).total === 1 && (await list(`fulfilment=HomeService&q=${o1.orderNumber}`)).total === 0, 'service and fabric filters');
  ok((await list(`customerId=${row.customerId}&pageSize=100`)).items.every(x => x.customerId === row.customerId), 'a customer filter shows only their orders');
  const before = (await call('GET', `${O}/counts`, null, admin)).data;
  ok(before.needsAction >= 0, '"needs action" counts orders waiting on staff');
  ok(!(await list('flag=attention&pageSize=100')).items.some(x => x.id === o1.id), 'an order waiting for the customer to pay is not waiting on staff');

  // ============================================================ rush
  const rush = (b, t = manager) => call('PUT', `${O}/${o1.id}/rush`, b, t);
  ok((await rush({ rush: true, reason: 'x' })).status === 400 && (await rush({ rush: true, reason: 'VIP customer, event on Friday' }, sup)).status === 403, 'rush needs a reason and the right permission');
  ok((await rush({ rush: true, reason: 'VIP customer, event on Friday' })).status === 204, 'an order is marked rush');
  ok((await rush({ rush: true, reason: 'Again please' })).status === 400, 'marking it twice is refused');
  const after = (await call('GET', `${O}/counts`, null, admin)).data;
  ok(after.rush === before.rush + 1, 'the rush count goes up');
  const first = (await list('pageSize=100')).items;
  ok(first[0].isRush && first.findIndex(x => x.id === o1.id) < first.findIndex(x => !x.isRush && x.status !== 'Completed'), 'rush orders sort to the top of the default view');
  ok((await list(`flag=rush&q=${o1.orderNumber}`)).items[0]?.flags.includes('Rush'), 'the rush filter finds it and it is flagged');
  const ov = (await call('GET', `${O}/${o1.id}/overview`, null, manager)).data;
  ok(ov.isRush && ov.customerName === row.customerName && ov.customerPhone && ov.next === 'Waiting for the customer to pay (or record a payment)', 'the order overview reports rush, customer and the next step');
  ok((await rush({ rush: false, reason: 'Event postponed' })).status === 204 && !(await list(`q=${o1.orderNumber}`)).items[0].isRush, 'rush can be removed');

  // ============================================================ promised date (needs a confirmed order)
  ok((await call('PUT', `${O}/${o1.id}/due-date`, { date: addDays(today, 10), reason: 'Customer asked' }, manager)).status === 400, 'an unconfirmed order cannot be given a promised date');
  const c = await confirmed(); createdIds.push(c.id);
  const crow = (await list(`q=${c.orderNumber}`)).items[0];
  ok(crow.status === 'Confirmed' && crow.promisedAtUtc, 'a confirmed order gets a promised date automatically');
  const lead = Math.round((new Date(crow.promisedAtUtc) - new Date(c.createdAtUtc)) / 86400000);
  ok(Math.abs(lead - shirt.estimatedDays) <= 1, `...the garment's lead time (${shirt.estimatedDays} days) after confirmation`);
  ok(crow.next === 'Assign to production' && crow.stage === 'preparation', 'its next step is production');
  const due = (b, t = manager) => call('PUT', `${O}/${c.id}/due-date`, { reason: 'Customer asked for a later date', ...b }, t);
  ok((await due({ date: addDays(today, -1) })).status === 400, 'a past date is refused');
  ok((await due({ date: addDays(today, 400) })).status === 400 && (await due({ date: 'soon' })).status === 400, 'too far away, or not a date, is refused');
  ok((await due({ date: addDays(today, 20), reason: '' })).status === 400 && (await due({ date: addDays(today, 20) }, sup)).status === 403, 'a reason and the permission are required');
  ok((await due({ date: addDays(today, 20) })).status === 204, 'the promised date is moved');
  ok((await due({ date: addDays(today, 20) })).status === 400, 'setting the same date is refused');
  const moved = (await call('GET', `${O}/${c.id}/overview`, null, manager)).data;
  ok(istDay(new Date(moved.promisedAtUtc)) === addDays(today, 20), 'the new date is the India day chosen');
  ok((await due({ date: today })).status === 204 && (await list(`q=${c.orderNumber}`)).items[0].flags.includes('Due soon'), 'a date today or tomorrow is flagged "Due soon"');
  const audit = (await call('GET', `/admin/audit-logs?action=OrderDueDateChanged&entityId=${c.id}&pageSize=5`, null, admin)).data.items;
  ok(audit.length >= 2 && audit[0].reason === 'Customer asked for a later date' && audit[0].integrity === 'ok', 'each change is audited with its reason');
  ok((await list('flag=overdue&pageSize=100')).items.every(x => x.flags.includes('Overdue')), 'the overdue filter only returns orders flagged overdue');
  const cd = (await call('GET', `/orders/${c.id}`, null, cust)).data;
  ok(cd.summary && !('notes' in cd) && !('isRush' in cd), 'the customer app contract is unchanged');
  ok((await list(`stage=preparation&pageSize=100`)).items.concat((await list('stage=production&pageSize=100')).items).every(x => x.promisedAtUtc), 'every confirmed open order has a promised date (older orders were backfilled)');

  // ============================================================ notes
  const note = (b, t = manager) => call('POST', `${O}/${c.id}/notes`, b, t);
  ok((await note({ text: 'x' })).status === 400 && (await note({ text: 'y'.repeat(1001) })).status === 400, 'a note must be 2–1000 characters');
  ok([401, 403].includes((await note({ text: 'hello there' }, tailor)).status) && [401, 403].includes((await note({ text: 'hello there' }, cust)).status), 'field staff and customers cannot add notes');
  const secret = `Customer wants the buttons in navy ${Date.now()}`;
  const n1 = await note({ text: secret });
  ok(n1.status === 200 && n1.data.mine && n1.data.author, 'a manager adds a note');
  const n2 = await note({ text: 'Fabric shade checked in daylight' }, inv);
  ok(n2.status === 200, 'inventory staff can add notes too (default permission)');
  const ov2 = (await call('GET', `${O}/${c.id}/overview`, null, inv)).data;
  ok(ov2.notes.length === 2 && ov2.notes.some(n => n.mine) && ov2.canNote === true && ov2.canSchedule === false, 'everyone with order access sees the notes; the page knows what they may do');
  ok((await call('DELETE', `${O}/${c.id}/notes/${n1.data.id}`, null, inv)).status === 403, 'staff cannot remove someone else\'s note');
  ok((await call('DELETE', `${O}/${c.id}/notes/${n1.data.id}`, null, manager)).status === 204, 'but can remove their own');
  ok((await call('DELETE', `${O}/${c.id}/notes/${n2.data.id}`, null, manager)).status === 204, 'and a manager can remove anyone\'s');
  ok((await call('DELETE', `${O}/${c.id}/notes/${n2.data.id}`, null, manager)).status === 404, 'removing twice is a 404');
  ok(!JSON.stringify((await call('GET', `/admin/audit-logs?entityId=${c.id}&pageSize=100`, null, admin)).data).includes(secret), 'note text is never copied into the audit log');

  // ============================================================ activity
  const act = (await call('GET', `${O}/${c.id}/activity`, null, manager)).data;
  ok(act.length >= 8 && act.every((e, i) => i === 0 || e.atUtc <= act[i - 1].atUtc), 'the activity trail is newest first');
  const titles = act.map(e => e.title);
  ok(titles.some(t => t === 'Confirmed') && titles.some(t => t.startsWith('Field visit assigned to')) && titles.some(t => /received \(Cash\)/.test(t)), 'it combines status changes, visits and payments');
  ok(titles.some(t => t === 'Promised date changed') && titles.some(t => t === 'Staff note added'), '...and promised-date changes and notes');
  ok(act.find(e => e.title === 'Promised date changed').detail === 'Customer asked for a later date', 'with the reason');
  ok(act.every(e => !e.title.includes(secret) && !(e.detail ?? '').includes(secret)), 'but never the note text');
  ok(act.some(e => e.by === 'Olivia Manager' || e.by), 'and who did it');
  const ai = (await call('GET', `${O}/${c.id}/activity`, null, inv)).data;
  ok(ai.some(e => e.kind === 'payment') && ai.filter(e => e.kind === 'payment').every(e => !e.title.includes('₹')), 'inventory staff see that a payment was made, but not how much');
  ok(act.some(e => e.kind === 'payment' && e.title.includes('₹')), 'managers see the amount');
  ok((await call('GET', `${O}/${crypto.randomUUID()}/activity`, null, manager)).status === 404, 'an unknown order is a 404');

  // ============================================================ export
  ok((await call('GET', `${O}/export`, null, manager)).status === 403, 'exporting is off for managers by default');
  const csv = await call('GET', `${O}/export?stage=preparation`, null, admin);
  ok(csv.status === 200 && /text\/csv/.test(csv.headers.get('content-type')) && csv.buf[0] === 0xef && csv.buf[1] === 0xbb, 'admins download a CSV with a byte-order mark');
  const header = csv.text.replace(/^﻿/, '').split('\r\n')[0];
  ok(header.startsWith('Order,Customer,Status') && header.endsWith('Total,Paid,Balance'), 'with money columns for a role that may see money');
  ok(csv.text.includes(c.orderNumber), 'and the filtered orders');
  const mp = (await roleOf('InventoryStaff')).permissions;
  try {
    ok((await access('InventoryStaff', [...mp, 'orders.export'])).status === 200, 'export granted to inventory staff');
    const icsv = await call('GET', `${O}/export`, null, inv);
    ok(icsv.status === 200 && !icsv.text.includes('Total,Paid'), 'their export has no money columns');
  } finally { if ((await roleOf('InventoryStaff')).isCustomised) await call('POST', '/admin/access/roles/InventoryStaff/reset', { reason: 'Smoke test cleanup' }, admin); }
  ok((await call('GET', '/admin/audit-logs?action=OrdersExported&pageSize=3', null, admin)).data.items.length >= 1, 'exports are audited');
} finally {
  for (const id of createdIds) await call('POST', `/orders/${id}/cancel`, { reason: 'Smoke test cleanup' }, manager);
}
console.log(`\nAll ${passed} checks passed.`);
