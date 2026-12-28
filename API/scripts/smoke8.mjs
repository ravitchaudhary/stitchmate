// Audit trail + settings: automatic capture, security events, filters, export, tamper detection, and settings that really change behaviour.
import { execFileSync } from 'node:child_process';
import { readFileSync } from 'node:fs';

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
  return { status: r.status, data, headers: r.headers, text };
}
const loginFull = async (e, p, staff) => (await call('POST', staff ? '/auth/staff/login' : '/auth/login', { email: e, password: p }));
const login = async (e, p, staff) => (await loginFull(e, p, staff)).data.accessToken;
const sleep = ms => new Promise(r => setTimeout(r, ms));

const admin = await login('admin@stitchmate.com', 'Admin@123', true);
const manager = await login('manager@stitchmate.com', 'Manager@123', true);
const tailor = await login('tailor@stitchmate.com', 'Tailor@123', true);
const cust = await login('customer@stitchmate.com', 'Customer@123', false);
const istToday = new Date(Date.now() + 330 * 60000).toISOString().slice(0, 10);
const audit = (qs = '') => call('GET', `/admin/audit-logs?pageSize=200&${qs}`, null, admin);
const latest = async qs => (await audit(qs)).data.items[0];
const setSettings = (values, reason = 'automated test') => call('PUT', '/admin/settings', { values, reason }, admin);
const DEFAULTS = { 'fabric.company_enabled': 'false', TaxPercent: '5', 'pricing.deposit_percent': '50', 'visits.ontime_grace_minutes': '15', 'orders.ageing_warn_days': '14', 'orders.ageing_critical_days': '30', 'notifications.sms_enabled': 'true', 'notifications.push_enabled': 'true', 'visits.offline_pack_max': '30' };

try {
  await setSettings({ 'fabric.company_enabled': 'true' }, 'these tests order company fabric');
  // ============================================================ access control
  for (const [name, t] of [['order manager', manager], ['assistant tailor', tailor], ['customer', cust]]) {
    const codes = [(await call('GET', '/admin/audit-logs', null, t)).status, (await call('GET', '/admin/audit-logs/facets', null, t)).status, (await call('GET', '/admin/audit-logs/export', null, t)).status, (await call('GET', '/admin/audit-logs/verify', null, t)).status, (await call('GET', '/admin/settings', null, t)).status, (await call('PUT', '/admin/settings', { values: { TaxPercent: '5' }, reason: 'x' }, t)).status];
    ok(codes.every(c => c === 403), `${name}: audit and settings are admin-only (all 6 endpoints refused)`);
  }

  // ============================================================ automatic capture of master-data changes
  const trouser = (await call('GET', '/admin/catalog/garments', null, admin)).data.find(g => g.code === 'M-TROUSER');
  const putGarment = price => call('PUT', `/admin/catalog/garments/${trouser.id}`, { categoryId: trouser.categoryId, code: trouser.code, name: trouser.name, description: trouser.description, imageId: trouser.imageId, baseStitchingPrice: price, estimatedDays: trouser.estimatedDays, isActive: true }, admin);
  const countFor = async id => (await audit(`entity=Garment&entityId=${id}`)).data.total;
  const n0 = await countFor(trouser.id);
  ok((await putGarment(trouser.baseStitchingPrice)).status === 200 && (await countFor(trouser.id)) === n0, 'saving a garment without changing anything writes no audit noise');
  const newPrice = trouser.baseStitchingPrice + 111;
  ok((await putGarment(newPrice)).status === 200, 'garment price changed');
  const e1 = await latest(`entity=Garment&entityId=${trouser.id}`);
  ok(e1.action === 'Updated' && e1.userName === 'Aarav Admin' && e1.role === 'Admin' && !!e1.ipAddress && e1.integrity === 'ok', 'the change is audited with who, role, source IP, and a valid seal');
  const d1 = (await call('GET', `/admin/audit-logs/${e1.id}`, null, admin)).data;
  const pc = d1.changes.find(c => c.field === 'BaseStitchingPrice');
  ok(pc && Number(pc.old) === trouser.baseStitchingPrice && Number(pc.new) === newPrice && d1.changes.length === 1, 'the entry records exactly the old and new price, and nothing else');
  ok(/BaseStitchingPrice/.test(e1.summary), 'the list summary says what changed');
  await putGarment(trouser.baseStitchingPrice); // restore

  const ftype = (await call('GET', '/admin/fabric/types', null, admin)).data[0];
  const sku = 'AUD-' + Date.now();
  const fab = (await call('POST', '/admin/fabric/variants', { fabricTypeId: ftype.id, sku, name: 'Audit test fabric', color: 'Grey', pattern: null, widthInches: 44, pricePerMeter: 100, reorderLevel: 5, imageId: null, isActive: true }, admin)).data;
  const c1 = await latest(`entity=FabricVariant&entityId=${fab.id}`);
  ok(c1.action === 'Created' && /Audit test fabric/.test(c1.summary), 'creating a fabric is audited');
  await call('PUT', `/admin/fabric/variants/${fab.id}`, { fabricTypeId: ftype.id, sku, name: 'Audit test fabric', color: 'Grey', pattern: null, widthInches: 44, pricePerMeter: 150, reorderLevel: 5, imageId: null, isActive: true }, admin);
  const pr = (await call('GET', `/admin/audit-logs/${(await latest(`entity=FabricVariant&entityId=${fab.id}`)).id}`, null, admin)).data.changes.find(c => c.field === 'PricePerMeter');
  ok(pr && Number(pr.old) === 100 && Number(pr.new) === 150, 'a fabric price change records 100 → 150');
  await call('PUT', `/admin/fabric/variants/${fab.id}`, { fabricTypeId: ftype.id, sku, name: 'Audit test fabric', color: 'Grey', pattern: null, widthInches: 44, pricePerMeter: 150, reorderLevel: 5, imageId: null, isActive: false }, admin);

  // ============================================================ staff accounts, passwords, sessions
  const email = `audit.${Date.now()}@stitchmate.com`;
  const created = await call('POST', '/admin/staff', { fullName: 'Audit Test Staff', email, phone: '+91 9000000099', password: 'short1', role: 'Supervisor' }, admin);
  ok(created.status === 400, 'a weak staff password is refused (needs 10+ characters with letters and numbers)');
  const staff = await call('POST', '/admin/staff', { fullName: 'Audit Test Staff', email, phone: '+91 9000000099', password: 'Initial-Pass-123', role: 'Supervisor' }, admin);
  ok(staff.status === 200, 'staff account created');
  const sc = await latest(`entity=AppUser&entityId=${staff.data.id}`);
  const sd = (await call('GET', `/admin/audit-logs/${sc.id}`, null, admin)).data;
  ok(sc.action === 'Created' && sd.changes.some(c => c.field === 'Role' && c.new === 'Supervisor') && !/Initial-Pass|PasswordHash/.test(sd.rawNew ?? ''), 'the new account is audited without any password or hash');
  const first = await loginFull(email, 'Initial-Pass-123', true);
  ok(first.status === 200, 'the new account can sign in');
  ok((await call('POST', `/admin/staff/${staff.data.id}/reset-password`, { newPassword: 'weak' }, admin)).status === 400, 'password reset enforces the same strength rule');
  ok((await call('POST', `/admin/staff/${staff.data.id}/reset-password`, { newPassword: 'Brand-New-Pass-456' }, manager)).status === 403, 'only an admin can reset a password');
  ok((await call('POST', `/admin/staff/${staff.data.id}/reset-password`, { newPassword: 'Brand-New-Pass-456' }, admin)).status === 204, 'admin resets the password');
  ok((await call('POST', '/auth/refresh-token', { refreshToken: first.data.refreshToken })).status === 401, 'the reset signed the user out everywhere (old refresh token is dead)');
  ok((await loginFull(email, 'Initial-Pass-123', true)).status === 401 && (await loginFull(email, 'Brand-New-Pass-456', true)).status === 200, 'old password rejected, new password works');
  const pw = await latest('action=PasswordReset');
  ok(pw && pw.entityId === staff.data.id && pw.userName === 'Aarav Admin', 'the reset is audited against the target account and the admin who did it');
  const s2 = await loginFull(email, 'Brand-New-Pass-456', true);
  ok((await call('POST', `/admin/staff/${staff.data.id}/sign-out`, null, admin)).status === 204 && (await call('POST', '/auth/refresh-token', { refreshToken: s2.data.refreshToken })).status === 401, '"Sign out everywhere" revokes live sessions');
  ok((await latest('action=SessionsRevoked')).entityId === staff.data.id, 'and is audited');

  // ============================================================ security events
  const bad = await loginFull('admin@stitchmate.com', 'WrongPassword!1', true);
  const unknown = await loginFull('nobody.here@stitchmate.com', 'WrongPassword!1', true);
  ok(bad.status === 401 && unknown.status === 401 && bad.data.title === unknown.data.title, 'a wrong password and an unknown email give the caller the same message');
  const lf = (await audit('category=security&action=LoginFailed')).data.items;
  const reasons = lf.slice(0, 2).map(x => x.reason);
  ok(reasons.includes('Wrong password') && reasons.includes('Unknown email'), 'but the audit trail records the real reason for each failed sign-in');
  const lfd = (await call('GET', `/admin/audit-logs/${lf[0].id}`, null, admin)).data;
  ok(!/WrongPassword/.test(JSON.stringify(lfd)) && !!lfd.row.ipAddress, 'a failed login records the email and IP but never the password');
  ok((await audit('category=security&action=LoginSucceeded')).data.total >= 1, 'successful sign-ins are audited');

  // ============================================================ search, filters, paging
  const all = await audit();
  ok(all.status === 200 && all.data.total > 20 && all.data.items.length > 0, 'the trail is searchable');
  ok((await audit(`from=${istToday}&to=${istToday}`)).data.total >= 5, 'date filter (India days) finds today’s entries');
  ok((await audit('from=2020-01-01&to=2020-01-31')).data.total === 0, 'an empty period returns nothing');
  ok((await audit(`from=${istToday}&to=2020-01-01`)).status === 400, 'start after end is rejected');
  const byUser = await audit(`userId=${e1.userId}`);
  ok(byUser.data.items.every(x => x.userId === e1.userId), 'user filter');
  ok((await audit('role=Admin')).data.items.every(x => x.role === 'Admin'), 'role filter');
  ok((await audit('entity=Garment')).data.items.every(x => x.entityName === 'Garment'), 'entity filter');
  ok((await audit(`q=${encodeURIComponent('Audit test fabric')}`)).data.total >= 1, 'free-text search finds entries by their content');
  ok((await audit('category=catalog')).data.items.every(x => ['Garment', 'FabricVariant', 'GarmentCategory', 'DesignOption', 'MeasurementMaster', 'FabricType', 'FabricBrand', 'FabricCategory', 'ConsumptionRule', 'ServiceArea', 'GeoCountry', 'GeoState', 'GeoDistrict', 'GeoCity'].includes(x.entityName) || x.action === 'GarmentMeasurementsChanged'), 'category "catalog" groups price/rule/catalogue changes');
  const p1 = (await call('GET', '/admin/audit-logs?pageSize=5&page=1', null, admin)).data, p2 = (await call('GET', '/admin/audit-logs?pageSize=5&page=2', null, admin)).data;
  ok(p1.items.length === 5 && p2.items.length === 5 && !p1.items.some(a => p2.items.some(b => a.id === b.id)), 'paging returns distinct pages');
  const fac = (await call('GET', '/admin/audit-logs/facets', null, admin)).data;
  ok(fac.actions.includes('Updated') && fac.actions.includes('LoginFailed') && fac.entities.includes('Garment') && fac.users.some(u => u.name === 'Aarav Admin'), 'facets list the actions, entities and people present in the trail');

  // ============================================================ export
  const exp = await fetch(`${BASE}/admin/audit-logs/export?from=${istToday}&to=${istToday}`, { headers: { Authorization: 'Bearer ' + admin } });
  const raw = Buffer.from(await exp.arrayBuffer()); // fetch().text() would silently drop the BOM, so check the raw bytes
  const csv = raw.toString('utf8').replace(/^﻿/, '');
  ok(exp.status === 200 && (exp.headers.get('content-type') ?? '').includes('text/csv') && raw[0] === 0xef && raw[1] === 0xbb && raw[2] === 0xbf && csv.split('\r\n')[0].includes('When (UTC)') && Number(exp.headers.get('x-row-count')) > 5, 'CSV export (Excel-ready, filtered)');
  ok(/BaseStitchingPrice/.test(csv) && /ok\r?\n/.test(csv), 'the export contains the changes and each entry’s integrity status');
  ok((await latest('action=AuditExported'))?.summary.includes('rows'), 'exporting the audit log is itself audited');

  // ============================================================ tamper evidence
  const v0 = (await call('GET', `/admin/audit-logs/verify?from=${istToday}&to=${istToday}`, null, admin)).data;
  ok(v0.tampered === 0 && v0.ok > 5, `integrity check: ${v0.ok} sealed entries verified, none altered`);
  const victim = await latest('action=PasswordReset');
  const conn = JSON.parse(readFileSync(new URL('../src/StitchMate.API/appsettings.json', import.meta.url), 'utf8')).ConnectionStrings.DefaultConnection;
  const sql = (q, id) => execFileSync('powershell', ['-NoProfile', '-Command', `$c = New-Object System.Data.SqlClient.SqlConnection($env:SM_CONN); $c.Open(); $m = $c.CreateCommand(); $m.CommandText = $env:SM_SQL; $p = $m.Parameters.AddWithValue('@id', [Guid]$env:SM_ID); [void]$m.ExecuteNonQuery(); $c.Close()`], { env: { ...process.env, SM_CONN: process.env.TEST_DB_CONNECTION ?? conn, SM_SQL: q, SM_ID: id } });
  const originalReason = (await call('GET', `/admin/audit-logs/${victim.id}`, null, admin)).data.row.reason;
  sql("UPDATE AuditLogs SET Reason = 'edited directly in the database' WHERE Id = @id", victim.id);
  const v1 = (await call('GET', `/admin/audit-logs/verify?from=${istToday}&to=${istToday}`, null, admin)).data;
  ok(v1.tampered === 1 && v1.tamperedIds.includes(victim.id), 'an entry edited directly in SQL Server is detected by the integrity check');
  ok((await call('GET', `/admin/audit-logs/${victim.id}`, null, admin)).data.row.integrity === 'tampered', 'and is flagged "tampered" when viewed');
  ok((await latest('action=AuditTamperDetected')) !== undefined, 'detecting tampering is itself logged');
  execFileSync('powershell', ['-NoProfile', '-Command', `$c = New-Object System.Data.SqlClient.SqlConnection($env:SM_CONN); $c.Open(); $m = $c.CreateCommand(); $m.CommandText = 'UPDATE AuditLogs SET Reason = @r WHERE Id = @id'; [void]$m.Parameters.AddWithValue('@r', $env:SM_R); [void]$m.Parameters.AddWithValue('@id', [Guid]$env:SM_ID); [void]$m.ExecuteNonQuery(); $c.Close()`], { env: { ...process.env, SM_CONN: process.env.TEST_DB_CONNECTION ?? conn, SM_R: originalReason, SM_ID: victim.id } });
  ok((await call('GET', `/admin/audit-logs/verify?from=${istToday}&to=${istToday}`, null, admin)).data.tampered === 0, 'restoring the original text makes the entry verify again (test row restored)');

  // ============================================================ settings: validation
  const list = (await call('GET', '/admin/settings', null, admin)).data;
  ok(list.length >= 9 && list.every(s => s.key && s.label && s.description && s.default !== undefined) && list.find(s => s.key === 'pricing.deposit_percent').value === '50', 'the settings catalogue lists each policy with its description, default and current value');
  ok((await setSettings({ 'nope.key': '1' })).status === 400, 'unknown settings are rejected');
  ok((await setSettings({ 'pricing.deposit_percent': '150' })).status === 400 && (await setSettings({ TaxPercent: 'abc' })).status === 400 && (await setSettings({ 'visits.ontime_grace_minutes': '2.5' })).status === 400 && (await setSettings({ 'notifications.sms_enabled': 'maybe' })).status === 400, 'out-of-range, non-numeric, fractional and non-boolean values are rejected');
  ok((await call('PUT', '/admin/settings', { values: { TaxPercent: '6' }, reason: '' }, admin)).status === 400, 'a reason is mandatory');
  ok((await setSettings({ 'orders.ageing_warn_days': '40', 'orders.ageing_critical_days': '20' })).status === 400, 'ageing warning must stay below the critical threshold');
  ok((await call('GET', '/admin/settings', null, admin)).data.find(s => s.key === 'TaxPercent').value === '5', 'a rejected save changes nothing');

  // ============================================================ settings: audited + really change behaviour
  const upd = await setSettings({ 'pricing.deposit_percent': '30', TaxPercent: '12' }, 'Festival season policy');
  ok(upd.status === 200 && upd.data.find(s => s.key === 'pricing.deposit_percent').isDefault === false, 'settings saved');
  const sa = await latest('action=SettingsChanged');
  const sad = (await call('GET', `/admin/audit-logs/${sa.id}`, null, admin)).data;
  ok(sa.reason === 'Festival season policy' && sad.changes.find(c => c.field === 'TaxPercent' && c.old === '5' && c.new === '12') && sad.changes.find(c => c.field === 'pricing.deposit_percent' && c.old === '50' && c.new === '30'), 'the change is audited with old values, new values and the reason');

  const shirt = (await call('GET', '/catalog/garments?gender=Male', null, cust)).data.find(g => g.code === 'M-SHIRT');
  const profile = (await call('GET', '/measurement-profiles', null, cust)).data[0];
  const fabric = (await call('GET', '/catalog/fabrics', null, cust)).data.find(f => f.sku === 'COT-WHT-44');
  const ravi = (await call('GET', '/admin/tailors', null, admin)).data.find(t => t.fullName === 'Ravi Assistant');
  let day = 2200 + Math.floor(Math.random() * 400);
  const vals = { chest: 40, waist: 34, shoulder: 18, neck: 15.5, sleeve_length: 25, garment_length: 29 };
  async function quotedOrder(chestNew) {
    const sub = (await call('POST', '/measurements/submit', { measurementProfileId: profile.id, garmentId: shirt.id, values: Object.entries(vals).map(([code, value]) => ({ code, value, unit: 'in' })) }, cust)).data;
    const orderId = (await call('POST', '/orders', { fabricSource: 'CompanyProvided', fulfilmentType: 'ShopService', items: [{ garmentId: shirt.id, measurementSetId: sub.measurementSetId, fabricVariantId: fabric.id, quantity: 1 }] }, cust)).data.summary.id;
    const s = new Date(Date.now() + 86400000 * day++); s.setUTCHours(9, 0, 0, 0);
    const visitId = (await call('POST', '/admin/visits/assign', { orderId, assistantTailorId: ravi.id, scheduledStartUtc: s, scheduledEndUtc: new Date(s.getTime() + 3600000) }, manager)).data.id;
    for (const st of ['Accepted', 'Arrived', 'InProgress']) await call('POST', `/visits/${visitId}/status`, { status: st }, tailor);
    const itemId = (await call('GET', `/visits/${visitId}`, null, tailor)).data.items[0].orderItemId;
    const ver = (await call('POST', `/visits/${visitId}/measurements/corrections`, { orderItemId: itemId, fields: [{ code: 'chest', value: chestNew, unit: 'in', status: 'Corrected', reason: 'Re-measured' }] }, tailor)).data;
    await call('POST', `/visits/${visitId}/submit`, { report: 'ok' }, tailor);
    return { orderId, ver };
  }

  // tax rate + deposit percentage are read from settings
  const A = await quotedOrder(41);
  const qa = (await call('GET', `/orders/${A.orderId}`, null, manager)).data;
  const base = qa.subtotal + qa.serviceCharge - qa.discountAmount;
  ok(Math.abs(qa.taxAmount - Math.round(base * 12) / 100) < 0.011, `the new quotation uses the 12% tax rate from settings (tax ${qa.taxAmount} on ${base})`);
  ok(qa.depositPercent === 30 && Math.abs(qa.depositAmount - Math.round(qa.summary.totalAmount * 30) / 100) < 0.011, 'the order exposes the configured deposit (so apps never hard-code 50%)');
  ok(qa.summary.status === 'Confirmed' && Math.abs(qa.summary.amountPaid - qa.depositAmount) < 0.011, 'the configured 30% deposit, paid before the visit, confirmed the order');

  // there is no supervisor review any more: even a large correction is verified straight away
  const B = await quotedOrder(60);
  ok(B.ver.status === 'Verified', 'a 50% correction is verified straight away (no review threshold)');

  // report thresholds
  await setSettings({ 'orders.ageing_warn_days': '7', 'orders.ageing_critical_days': '20', 'visits.ontime_grace_minutes': '30' }, 'test report thresholds');
  const ag = (await call('GET', '/admin/reports/ageing', null, admin)).data;
  ok(ag.kpis.some(k => k.label === 'Older than 7 days'), 'the ageing report uses the configured warning threshold');
  const vr = (await call('GET', `/admin/reports/visits?from=${istToday}&to=${istToday}`, null, admin)).data;
  ok(vr.kpis.find(k => k.label === 'On-time arrival').hint.includes('30 min'), 'the visit report uses the configured on-time grace');
} finally {
  const r = await setSettings(DEFAULTS, 'automated test cleanup: restore defaults');
  console.log(r.status === 200 ? '(settings restored to defaults)' : `!! could not restore settings: ${r.status}`);
}
const final = (await call('GET', '/admin/settings', null, admin)).data;
ok(final.every(s => s.isDefault), 'all settings are back to their defaults');
console.log(`\nAll ${passed} checks passed.`);
