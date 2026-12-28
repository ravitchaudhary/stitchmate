// Dashboard and analytics: permission-aware, IST days, consistent with the existing reports, and reacting to real changes.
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
const admin = await login('admin@stitchmate.com', 'Admin@123', true);
const manager = await login('manager@stitchmate.com', 'Manager@123', true);
const sup = await login('supervisor@stitchmate.com', 'Super@123', true);
const inv = await login('inventory@stitchmate.com', 'Stock@123', true);
const prod = await login('production@stitchmate.com', 'Prod@123', true);
const qc = await login('quality@stitchmate.com', 'Quality@123', true);
const tailor = await login('tailor@stitchmate.com', 'Tailor@123', true);
const cust = await login('customer@stitchmate.com', 'Customer@123', false);
const istDay = (d = new Date()) => new Date(d.getTime() + 330 * 60000).toISOString().slice(0, 10);
const addDays = (day, n) => { const d = new Date(`${day}T00:00:00Z`); d.setUTCDate(d.getUTCDate() + n); return d.toISOString().slice(0, 10); };
const today = istDay();
const dash = async t => (await call('GET', '/admin/dashboard', null, t)).data;
const ana = async (q, t = manager) => call('GET', '/admin/analytics' + (q ? '?' + q : ''), null, t);
const kpi = (r, k) => r.kpis.find(x => x.key === k);
const sleep = ms => new Promise(r => setTimeout(r, ms));
const access = (role, perms, reason = 'Smoke test') => call('PUT', `/admin/access/roles/${role}`, { permissions: perms, reason }, admin);
const roleOf = async name => (await call('GET', '/admin/access/roles', null, admin)).data.roles.find(r => r.role === name);

// ============================================================ who can open what
for (const [n, t] of [['admin', admin], ['order manager', manager], ['supervisor', sup]]) {
  ok((await call('GET', '/admin/dashboard', null, t)).status === 200, `${n} opens the dashboard`);
  ok((await ana('', t)).status === 200, `${n} opens analytics`);
}
for (const [n, t] of [['inventory', inv], ['production tailor', prod], ['quality checker', qc], ['assistant tailor', tailor], ['customer', cust]]) {
  ok([401, 403].includes((await call('GET', '/admin/dashboard', null, t)).status), `${n} cannot open the dashboard`);
  ok([401, 403].includes((await ana('', t)).status), `${n} cannot open analytics`);
}
ok((await call('GET', '/admin/dashboard')).status === 401 && (await ana('', '')).status === 401, 'signed-out callers are refused');

// ============================================================ dashboard shape and consistency
const d = await dash(manager);
ok(d.todayIst === today, `"today" is the India day (${today})`);
ok(d.finance === true && d.kpis.some(k => k.key === 'collected-today') && d.kpis.some(k => k.key === 'collected-month') && d.kpis.some(k => k.key === 'outstanding'), 'a role with the sales permission sees collections and balances');
ok(d.kpis.some(k => k.key === 'orders-today') && d.kpis.some(k => k.key === 'orders-month') && d.kpis.some(k => k.key === 'open'), 'order counts are present');
ok(d.kpis.filter(k => k.previous !== null).every(k => k.previousLabel), 'every comparison says what it is compared with');
ok(d.trend.length === 30 && d.trend[29].day === today && d.trend[0].day === addDays(today, -29), 'the trend covers the last 30 India days, ending today');
ok(d.trend.every((p, i) => i === 0 || p.day > d.trend[i - 1].day), 'trend days are in order');
ok(d.pipeline.length === 6 && d.pipeline.every(p => Number.isInteger(p.count) && p.count >= 0), 'the pipeline has six stages');
const stageOf = key => d.pipeline.find(p => p.key === key).count;
const total = async s => (await call('GET', `/orders?status=${s}&pageSize=5`, null, admin)).data.total;
const verif = (await total('VerificationPending')) + (await total('VisitAssigned')) + (await total('ReviewRequired'));
ok(stageOf('verification') === verif, 'the verification stage matches the orders list');
ok(stageOf('hold') === await total('OnHold'), 'the on-hold stage matches the orders list');
ok(d.attention.every((a, i, arr) => a.count > 0 && a.link.startsWith('/') && (i === 0 || { critical: 0, warn: 1, info: 2 }[a.severity] >= { critical: 0, warn: 1, info: 2 }[arr[i - 1].severity])), 'attention items are non-empty, linked and sorted by severity');
// same definition as the Sales report, so the two never disagree
const sales = (await call('GET', `/admin/reports/sales?from=${today}&to=${today}`, null, manager)).data;
const salesCollected = sales.kpis.find(k => k.label === 'Cash collected').value;
ok(Math.abs(d.kpis.find(k => k.key === 'collected-today').value - salesCollected) < 0.01, `"collected today" equals the Sales report for today (${salesCollected})`);

// ============================================================ permission-aware sections
const ds = await dash(sup);
ok(ds.finance === false && !ds.kpis.some(k => /collected|outstanding/.test(k.key)), 'a supervisor gets no money figures');
ok((ds.topGarments ?? []).every(g => g.revenue === null), '...not even in the garment list');
ok(ds.schedule !== null && ds.corrections !== null, 'but still gets visits and measurement sections');
const dm = await dash(admin);
ok(dm.finance && dm.lowStock !== null && dm.schedule !== null, 'admin sees every section');

// ============================================================ the dashboard reacts to real work
const shirt = (await call('GET', '/catalog/garments?gender=Male', null, cust)).data.find(g => g.code === 'M-SHIRT');
const profile = (await call('GET', '/measurement-profiles', null, cust)).data[0];
const fabric = (await call('GET', '/catalog/fabrics', null, cust)).data.find(f => f.sku === 'COT-WHT-44');
const ravi = (await call('GET', '/admin/tailors', null, admin)).data.find(t => t.fullName === 'Ravi Assistant');
const vals = { chest: 40, waist: 34, shoulder: 18, neck: 15.5, sleeve_length: 25, garment_length: 29 };
const before = await dash(manager);
const anaBefore = (await ana(`from=${today}&to=${today}`)).data;
const sub = (await call('POST', '/measurements/submit', { measurementProfileId: profile.id, garmentId: shirt.id, values: Object.entries(vals).map(([code, value]) => ({ code, value, unit: 'in' })) }, cust)).data;
const order = (await call('POST', '/orders', { fabricSource: 'CompanyProvided', fulfilmentType: 'ShopService', items: [{ garmentId: shirt.id, measurementSetId: sub.measurementSetId, fabricVariantId: fabric.id, quantity: 1 }] }, cust)).data.summary;
ok(!!order?.id, 'a new order is placed');
const after = await dash(manager);
const val = (x, k) => x.kpis.find(q => q.key === k).value;
ok(val(after, 'orders-today') === val(before, 'orders-today') + 1 && val(after, 'orders-month') === val(before, 'orders-month') + 1, 'new-order counts go up by one');
ok(val(after, 'open') === val(before, 'open') + 1, '"orders in progress" goes up by one');
const att = d => d.attention.find(a => a.key === 'unassigned')?.count ?? 0;
ok(att(after) === att(before), 'an unpaid order is not yet waiting for a field person');
ok(after.trend[29].orders === before.trend[29].orders + 1, "today's bar in the trend goes up by one");
const dd = (await call('GET', `/orders/${order.id}`, null, manager)).data;
await call('POST', `/orders/${order.id}/pay`, { amount: dd.depositAmount, method: 'Cash', idempotencyKey: 'dep' + Date.now() }, manager);
const afterPay = await dash(manager);
ok(att(afterPay) === att(before) + 1, 'once the customer has paid it is "waiting for a field person"');
const slot = new Date(Date.now() + 40 * 60000); slot.setUTCSeconds(0, 0);
const sameDay = istDay(slot) === today;
const assign = await call('POST', '/admin/visits/assign', { orderId: order.id, assistantTailorId: ravi.id, scheduledStartUtc: slot, scheduledEndUtc: new Date(slot.getTime() + 3600000) }, manager);
if (sameDay && assign.status === 200) {
  const a2 = await dash(manager);
  ok(att(a2) === att(afterPay) - 1, 'assigning a visit clears it from "waiting for a field person"');
  const item = a2.schedule.find(s => s.orderNumber === order.orderNumber);
  ok(item && item.tailor === 'Ravi Assistant' && item.late === false, "the visit appears in today's schedule, not late");
  ok(a2.kpis.find(k => k.key === 'visits-today').value >= 1, '"visits today" counts it');
} else console.log('(skipped schedule checks: slot not on today\'s India date or tailor busy)', assign.status);

// ============================================================ analytics: shape
const a30 = (await ana('')).data;
ok(a30.to === today && a30.from === addDays(today, -29) && a30.previousTo === addDays(today, -30) && a30.previousFrom === addDays(today, -59), 'defaults to the last 30 days against the 30 before');
ok(a30.granularity === 'day' && a30.charts[0].points.length === 30, 'daily buckets for a 30-day range');
ok(['orders', 'confirmed', 'conversion', 'cancel', 'customers'].every(k => kpi(a30, k)), 'core KPIs are present');
ok(kpi(a30, 'booked') && kpi(a30, 'collected') && kpi(a30, 'aov') && a30.finance, 'money KPIs are present for roles with the sales permission');
ok(a30.funnel.length === 6 && a30.funnel[0].pctOfStart === 100 && a30.funnel.every((s, i, f) => i === 0 || s.count <= f[i - 1].count), 'the funnel starts at 100% and never grows');
ok(a30.funnel[0].count === kpi(a30, 'orders').value, 'funnel start equals orders received');
ok(a30.cycle.length === 5 && a30.cycle.every(c => (c.medianDays === null) === (c.samples === 0) && (c.medianDays === null || (c.medianDays >= 0 && c.p90Days >= c.medianDays))), 'cycle times are sensible (median ≤ 90th percentile)');
ok(a30.mix.filter(m => m.group === 'Fabric').reduce((s, m) => s + m.count, 0) === kpi(a30, 'orders').value, 'the fabric-source mix adds up to orders received');
ok(a30.tables.map(t => t.key).join() === 'garments,areas,customers,methods,cancellations', 'tables: garments, areas, customers, methods, cancellations');
ok(a30.notes.length >= 3, 'the definitions are explained in plain words');

// ============================================================ analytics: consistency with reports
const s30 = (await call('GET', `/admin/reports/sales?from=${a30.from}&to=${a30.to}`, null, manager)).data;
const sv = l => s30.kpis.find(k => k.label === l).value;
ok(kpi(a30, 'confirmed').value === sv('Orders booked'), 'orders confirmed equals "Orders booked" in the Sales report');
ok(Math.abs(kpi(a30, 'booked').value - sv('Booked value')) < 0.01, 'booked value equals the Sales report');
ok(Math.abs(kpi(a30, 'collected').value - sv('Cash collected')) < 0.01, 'cash collected equals the Sales report');
const chartTotal = (c, s) => c.points.reduce((x, p) => x + p[s], 0);
ok(chartTotal(a30.charts[0], 'received') === kpi(a30, 'orders').value && chartTotal(a30.charts[0], 'confirmed') === kpi(a30, 'confirmed').value, 'the order chart adds up to the KPIs');
ok(Math.abs(chartTotal(a30.charts[1], 'collected') - kpi(a30, 'collected').value) < 0.01, 'the money chart adds up to the KPIs');

// ============================================================ analytics: ranges and buckets
const wk = (await ana(`from=${addDays(today, -89)}&to=${today}&granularity=auto`)).data;
ok(wk.granularity === 'week' && wk.charts[0].points.every(p => new Date(p.bucket + 'T00:00:00Z').getUTCDay() === 1), '90 days groups by week, each week starting on a Monday');
const mo = (await ana(`from=${addDays(today, -299)}&to=${today}`)).data;
ok(mo.granularity === 'month' && mo.charts[0].points.every(p => /^\d{4}-\d{2}$/.test(p.bucket)), '300 days groups by month');
ok(chartTotal(mo.charts[0], 'received') === kpi(mo, 'orders').value, 'monthly buckets still add up');
const forced = (await ana(`from=${addDays(today, -13)}&to=${today}&granularity=week`)).data;
ok(forced.granularity === 'week', 'granularity can be chosen explicitly');
ok((await ana(`from=${today}&to=${addDays(today, -1)}`)).status === 400, 'an inverted range is refused');
ok((await ana(`from=${addDays(today, -400)}&to=${today}`)).status === 400, 'more than a year is refused');
ok((await ana('from=yesterday')).status === 400, 'a bad date is refused');
const fut = (await ana(`from=${today}&to=${addDays(today, 30)}`)).data;
ok(fut.to === today, 'the end date is capped at today');
const oneDay = (await ana(`from=${today}&to=${today}`)).data;
ok(oneDay.charts[0].points.length === 1 && oneDay.previousFrom === addDays(today, -1), 'a single day compares with the day before');

// ============================================================ analytics reflects new orders, and hides money from non-finance roles
ok(kpi(oneDay, 'orders').value === kpi(anaBefore, 'orders').value + 1, "today's orders received goes up by one");
ok(oneDay.funnel[0].count === anaBefore.funnel[0].count + 1 && oneDay.funnel[1].count === anaBefore.funnel[1].count + 1 && oneDay.funnel[2].count === anaBefore.funnel[2].count, 'the funnel adds the order at the placed and paid steps only');
const as = (await ana('', sup)).data;
ok(as.finance === false && !kpi(as, 'booked') && !kpi(as, 'collected') && !kpi(as, 'aov'), 'a supervisor gets no money KPIs');
ok(as.charts.length === 1 && as.tables.every(t => !['customers', 'methods'].includes(t.key)), '...no money chart, no customer-spend or payment tables');
ok(as.tables.find(t => t.key === 'garments').columns.join() === 'Garment,Units,Share', '...and the garment table has no value column');
ok(JSON.stringify(as).indexOf('"money"') === -1, 'no money-formatted field reaches a supervisor at all');
ok(as.notes.some(n => /hidden/.test(n)), 'they are told why money is hidden');

// ============================================================ follows the permission matrix
const invPerms = (await roleOf('InventoryStaff')).permissions;
try {
  ok((await access('InventoryStaff', [...invPerms, 'analytics.view'])).status === 200, 'analytics granted to inventory staff');
  const ai = await ana('', inv);
  ok(ai.status === 200 && ai.data.finance === false, 'they can open it straight away, without money');
  ok((await access('InventoryStaff', invPerms)).status === 200 && [401, 403].includes((await ana('', inv)).status), 'and lose it again when revoked');
  const mp = (await roleOf('OrderManager')).permissions;
  await access('OrderManager', mp.filter(k => k !== 'reports.finance'));
  const nf = (await ana('', manager)).data;
  ok(nf.finance === false && !kpi(nf, 'booked'), 'removing the sales permission hides money from the analytics at once');
  ok((await dash(manager)).finance === false, '...and from the dashboard');
} finally {
  for (const r of ['OrderManager', 'InventoryStaff']) if ((await roleOf(r)).isCustomised) await call('POST', `/admin/access/roles/${r}/reset`, { reason: 'Smoke test cleanup' }, admin);
}
// cleanup of the order created above so repeated runs do not pile up
await call('POST', `/orders/${order.id}/cancel`, { reason: 'Smoke test' }, manager);
const cancelled = (await ana(`from=${today}&to=${today}`)).data;
ok(kpi(cancelled, 'cancel').value > 0 && cancelled.tables.find(t => t.key === 'cancellations').rows.some(r => r[0] === 'Smoke test'), 'a cancelled order shows up in the cancellation rate and its reason is listed');
console.log(`\nAll ${passed} checks passed.`);
