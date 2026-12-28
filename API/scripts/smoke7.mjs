// Reports: authorization, validation, and that figures match real activity (compares before/after around a full order).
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

const cust = await login('customer@stitchmate.com', 'Customer@123', false);
const admin = await login('admin@stitchmate.com', 'Admin@123', true);
const manager = await login('manager@stitchmate.com', 'Manager@123', true);
const supervisor = await login('supervisor@stitchmate.com', 'Super@123', true);
const inventory = await login('inventory@stitchmate.com', 'Stock@123', true);
const quality = await login('quality@stitchmate.com', 'Quality@123', true);
const production = await login('production@stitchmate.com', 'Prod@123', true);
const tailor = await login('tailor@stitchmate.com', 'Tailor@123', true);

const istToday = new Date(Date.now() + 330 * 60000).toISOString().slice(0, 10);
const istTomorrow = new Date(Date.now() + 330 * 60000 + 86400000).toISOString().slice(0, 10);
const run = (key, token = admin, q = `?from=${istToday}&to=${istToday}`) => call('GET', `/admin/reports/${key}${q}`, null, token);
const kpi = (rep, label) => rep.data.kpis.find(k => k.label === label)?.value;
const table = (rep, key) => rep.data.tables.find(t => t.key === key);
const ALL = ['sales', 'ageing', 'delivery', 'production', 'fabric-variance', 'inventory', 'visits', 'workload', 'measurement-quality'];

// ---------------------------------------------------------------- access control
const listOf = async t => (await call('GET', '/admin/reports', null, t)).data.map(r => r.key);
ok((await listOf(admin)).length === 9 && (await listOf(manager)).length === 9, 'admin and order manager see all 9 reports');
const sup = await listOf(supervisor);
ok(sup.length === 8 && !sup.includes('sales'), 'a supervisor sees every report except sales (financial)');
ok(JSON.stringify(await listOf(inventory)) === '["inventory"]', 'inventory staff see only the inventory report');
ok(JSON.stringify(await listOf(quality)) === '["production"]', 'quality checkers see only the production report');
ok((await call('GET', '/admin/reports', null, tailor)).status === 403 && (await call('GET', '/admin/reports', null, cust)).status === 403, 'assistant tailors and customers cannot open reports');
ok((await run('sales', supervisor)).status === 403, 'sales is refused for a supervisor (checked on the server, not just hidden)');
ok((await run('sales', inventory)).status === 403 && (await run('visits', inventory)).status === 403, 'inventory staff are refused other reports');
ok((await run('inventory', inventory)).status === 200 && (await run('production', quality)).status === 200, 'inventory staff and quality checkers can run theirs');
ok((await call('GET', '/admin/reports/nope', null, admin)).status === 404, 'unknown report is a 404');
ok((await run('sales', admin, `?from=${istTomorrow}&to=${istToday}`)).status === 400, 'start after end is rejected');
ok((await run('sales', admin, '?from=2020-01-01&to=2026-01-01')).status === 400, 'ranges over a year are rejected');

// ---------------------------------------------------------------- every report runs and is well-formed
const base = {};
for (const k of ALL) {
  const r = await run(k);
  const d = r.data;
  ok(r.status === 200 && Array.isArray(d.kpis) && d.kpis.length > 0 && Array.isArray(d.charts) && Array.isArray(d.tables) && d.title && d.generatedAtUtc, `report "${k}" runs`);
  ok(d.tables.every(t => t.columns.length === t.formats.length && t.rows.every(row => row.length === t.columns.length)), `"${k}": every table row matches its columns`);
  base[k] = r;
}

// ---------------------------------------------------------------- real activity -> report figures
const shirt = (await call('GET', '/catalog/garments?gender=Male', null, cust)).data.find(g => g.code === 'M-SHIRT');
const profile = (await call('GET', '/measurement-profiles', null, cust)).data[0];
const vals = { chest: 40, waist: 34, shoulder: 18, neck: 15.5, sleeve_length: 25, garment_length: 29 };
const sub = (await call('POST', '/measurements/submit', { measurementProfileId: profile.id, garmentId: shirt.id, values: Object.entries(vals).map(([code, value]) => ({ code, value, unit: 'in' })) }, cust)).data;
const fabric = (await call('GET', '/catalog/fabrics', null, cust)).data.find(f => f.sku === 'COT-WHT-44');
const order = (await call('POST', '/orders', { fabricSource: 'CompanyProvided', fulfilmentType: 'ShopService', items: [{ garmentId: shirt.id, measurementSetId: sub.measurementSetId, fabricVariantId: fabric.id, quantity: 1 }] }, cust)).data;
const orderId = order.summary.id, orderNo = order.summary.orderNumber;

const t1 = (await call('GET', '/admin/tailors', null, admin)).data.find(t => t.fullName === 'Ravi Assistant');
let visitId;
for (let a = 0; a < 8 && !visitId; a++) { // tomorrow, random slot, so it lands in the "next 7 days" workload report
  const s = new Date(Date.now() + 86400000); s.setUTCHours(1 + Math.floor(Math.random() * 18), Math.floor(Math.random() * 4) * 15, 0, 0);
  const r = await call('POST', '/admin/visits/assign', { orderId, assistantTailorId: t1.id, scheduledStartUtc: s, scheduledEndUtc: new Date(s.getTime() + 600000) }, manager);
  if (r.status === 200) visitId = r.data.id;
}
ok(!!visitId, 'setup: a visit was scheduled for tomorrow');
for (const s of ['Accepted', 'Arrived', 'InProgress']) await call('POST', `/visits/${visitId}/status`, { status: s }, tailor);
const itemId = (await call('GET', `/visits/${visitId}`, null, tailor)).data.items[0].orderItemId;
const ver = await call('POST', `/visits/${visitId}/measurements/corrections`, { orderItemId: itemId, fields: [{ code: 'chest', value: 41, unit: 'in', status: 'Corrected', reason: 'Re-measured' }] }, tailor);
ok(ver.status === 200, 'setup: measurements corrected by the tailor');
await call('POST', `/visits/${visitId}/submit`, { report: 'ok' }, tailor);
const quoted = (await call('GET', `/orders/${orderId}`, null, manager)).data;
await call('GET', `/orders/${orderId}`, null, cust);
const total = quoted.summary.totalAmount;
const estMeters = quoted.items[0].fabricMeters;
ok((await call('POST', `/orders/${orderId}/pay`, { amount: total - quoted.summary.amountPaid, method: 'Cash', idempotencyKey: 'rep' + Date.now() }, manager)).status === 200, `setup: order paid in full (${total})`);

// production with actual fabric recorded
const pt = (await call('GET', '/admin/production-tailors', null, manager)).data[0];
const task = (await call('POST', '/production/tasks', { orderItemId: itemId, productionTailorId: pt.id }, manager)).data;
const actual = Math.round((estMeters * 1.2) * 100) / 100; // 20% over the estimate
ok((await call('POST', `/production/tasks/${task.id}/complete`, null, production)).status === 204, 'setup: cutting started (no body needed)');
ok((await call('POST', `/production/tasks/${task.id}/complete`, { actualFabricMeters: -3 }, production)).status === 400, 'a nonsensical actual fabric amount is rejected');
ok((await call('POST', `/production/tasks/${task.id}/complete`, { actualFabricMeters: actual }, production)).status === 204, `cutting finished with ${actual} m actually used (estimate ${estMeters} m)`);
const tl = (await call('GET', '/production/tasks', null, production)).data.find(t => t.id === task.id);
ok(tl.estimatedFabricMeters === estMeters && tl.actualFabricMeters === actual && tl.cuttingStarted === true, 'the task list carries the estimate, the actual and the cutting state (for the screen prompt)');
await call('POST', `/production/tasks/${task.id}/complete`, null, production); // stitching -> finishing
await call('POST', `/production/tasks/${task.id}/complete`, null, production); // finishing -> done
ok((await call('POST', `/production/tasks/${task.id}/quality`, { passed: true }, quality)).status === 204, 'setup: passed quality; order is ready for collection');

// ---- compare
const after = {}; for (const k of ALL) after[k] = await run(k);
ok(kpi(after.sales, 'Orders booked') === kpi(base.sales, 'Orders booked') + 1, 'sales: one more order booked');
ok(Math.abs(kpi(after.sales, 'Booked value') - kpi(base.sales, 'Booked value') - total) < 0.01, 'sales: booked value rose by exactly the order total');
ok(Math.abs(kpi(after.sales, 'Cash collected') - kpi(base.sales, 'Cash collected') - total) < 0.01, 'sales: cash collected rose by exactly the payment');
const cashRow = table(after.sales, 'methods').rows.find(r => r[0] === 'Cash');
ok(cashRow && cashRow[2] >= total, 'sales: the payment shows under the Cash method');
ok(table(after.sales, 'garments').rows.some(r => r[0] === shirt.name), 'sales: revenue by garment includes the shirt');
ok(kpi(after.ageing, 'Open orders') === kpi(base.ageing, 'Open orders') + 1, 'ageing: the new order is counted as open');
ok(kpi(after.production, 'Garments completed') === kpi(base.production, 'Garments completed') + 1, 'production: one more garment completed');
ok(kpi(after['measurement-quality'], 'Garments verified') === kpi(base['measurement-quality'], 'Garments verified') + 1, 'measurement quality: one more garment verified');
const chestBefore = table(base['measurement-quality'], 'fields').rows.find(r => r[0] === 'Chest')?.[1] ?? 0;
const chestAfter = table(after['measurement-quality'], 'fields').rows.find(r => r[0] === 'Chest')?.[1] ?? 0;
ok(chestAfter === chestBefore + 1, 'measurement quality: the chest correction is counted');
const fv = table(after['fabric-variance'], 'worst').rows.find(r => r[0] === orderNo);
ok(fv && Math.abs(fv[2] - estMeters) < 0.01 && Math.abs(fv[3] - actual) < 0.01 && fv[5] > 15 && fv[5] < 25, `fabric variance: order shows estimate ${estMeters}, actual ${actual}, about +20%`);
ok(table(after['fabric-variance'], 'rules').rows.some(r => String(r[0]).includes('Shirt')), 'fabric variance: attributed to the shirt consumption rule');
ok(kpi(after.delivery, 'Orders ready') === kpi(base.delivery, 'Orders ready') + 1, 'delivery: the order is counted as ready');
ok(table(after.delivery, 'late').rows.every(r => r[0] !== orderNo), 'delivery: finished quickly, so not listed as late');
ok(kpi(after.workload, 'Scheduled this week') === kpi(base.workload, 'Scheduled this week') + 1, 'workload: tomorrow’s visit is in the next-7-days plan');
const wk = await run('visits', admin, `?from=${istToday}&to=${istTomorrow}`);
ok(kpi(wk, 'Visits scheduled') >= 1 && table(wk, 'tailors').rows.some(r => r[0] === 'Ravi Assistant'), 'visits: shows the tailor’s visit');
const issue = table(after.inventory, 'movements').rows.find(r => r[0] === 'Issue');
ok(issue && issue[2] >= estMeters, 'inventory: fabric issued for cutting appears in the stock movements');
ok(table(after.inventory, 'fabrics').rows.some(r => r[0] === 'COT-WHT-44'), 'inventory: lists the fabric with stock and cover');
console.log(`\nAll ${passed} checks passed.`);
