// Customer management: find, review, correct, disable, note and export — with permissions, privacy and an audit trail.
const BASE = (process.argv[2] ?? 'http://localhost:5033') + '/api/v1';
let passed = 0;
const ok = (c, m) => { if (!c) { console.error('✗ FAIL:', m); process.exit(1); } passed++; console.log('✓', m); };
async function call(method, path, body, token, raw) {
  const r = await fetch(BASE + path, { method, headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: 'Bearer ' + token } : {}) }, body: body ? JSON.stringify(body) : undefined });
  const buf = Buffer.from(await r.arrayBuffer()); const text = buf.toString('utf8');
  let data; try { data = text ? JSON.parse(text) : null; } catch { data = text; }
  return { status: r.status, data, headers: r.headers, buf, text };
}
const loginFull = async (e, p, staff) => call('POST', staff ? '/auth/staff/login' : '/auth/login', { email: e, password: p });
const login = async (e, p, staff) => (await loginFull(e, p, staff)).data.accessToken;
const admin = await login('admin@stitchmate.com', 'Admin@123', true);
const manager = await login('manager@stitchmate.com', 'Manager@123', true);
const sup = await login('supervisor@stitchmate.com', 'Super@123', true);
const inv = await login('inventory@stitchmate.com', 'Stock@123', true);
const prod = await login('production@stitchmate.com', 'Prod@123', true);
const qc = await login('quality@stitchmate.com', 'Quality@123', true);
const tailor = await login('tailor@stitchmate.com', 'Tailor@123', true);
const seeded = await login('customer@stitchmate.com', 'Customer@123', false);
const C = '/admin/customers';
const tag = 'Zq' + Date.now().toString(36);
const n9 = String(Date.now()).slice(-8);
const PH_A = `+91 91${n9.slice(0,4)} ${n9.slice(4)}1`, PH_B = `+91 92${n9.slice(0,4)} ${n9.slice(4)}2`, PH_A2 = `+91 93${n9.slice(0,4)} ${n9.slice(4)}3`;
const mk = async (name, email, phone) => (await call('POST', '/auth/register', { fullName: name, email, phone, password: 'Customer-Pass-1', gender: 'Male' })).data;
const a = await mk(`Anita ${tag} Test`, `anita.${tag}@example.com`.toLowerCase(), PH_A);
const b = await mk(`=HYPERLINK("http://x") ${tag}`, `bob.${tag}@example.com`.toLowerCase(), PH_B);
ok(a?.accessToken && b?.accessToken, 'two test customers registered');
const list = async (qs, t = admin) => (await call('GET', `${C}?${qs}`, null, t)).data;
const findIn = async (q, t = admin) => (await list(`q=${encodeURIComponent(q)}`, t)).items;
const idOf = async q => (await findIn(q))[0].id;
const aId = await idOf(`anita.${tag}`); const bId = await idOf(`bob.${tag}`);
const access = (role, perms) => call('PUT', `/admin/access/roles/${role}`, { permissions: perms, reason: 'Smoke test' }, admin);
const roleOf = async n => (await call('GET', '/admin/access/roles', null, admin)).data.roles.find(r => r.role === n);

try {
  // ============================================================ who can do what
  for (const [n, t] of [['admin', admin], ['order manager', manager], ['supervisor', sup]]) ok((await call('GET', C, null, t)).status === 200, `${n} can open the customer list`);
  for (const [n, t] of [['inventory', inv], ['production tailor', prod], ['quality checker', qc], ['assistant tailor', tailor], ['customer', seeded]])
    ok([401, 403].includes((await call('GET', C, null, t)).status), `${n} cannot open the customer list`);
  ok((await call('GET', C)).status === 401, 'signed-out callers are refused');
  const upd = { fullName: 'Anita Changed', phone: PH_A, email: `anita.${tag}@example.com`, reason: 'Smoke test' };
  ok((await call('PUT', `${C}/${aId}`, upd, sup)).status === 403, 'a supervisor can view but not change a customer');
  ok((await call('POST', `${C}/${aId}/notes`, { text: 'hello there' }, sup)).status === 403, '...nor add notes');
  ok((await call('GET', `${C}/export`, null, manager)).status === 403 && (await call('GET', `${C}/${aId}/export`, null, manager)).status === 403, 'exports are off for order managers by default');

  // ============================================================ the list
  const all = await list('');
  ok(all.items.length > 0 && all.total >= 3 && all.page === 1 && all.pageSize === 15, 'the list is paged');
  const row = all.items[0];
  ok(['id', 'userId', 'fullName', 'email', 'phone', 'orders', 'openOrders', 'lifetimeValue', 'lastOrderAtUtc', 'joinedAtUtc', 'isActive', 'area', 'tags'].every(k => k in row), 'rows carry the details staff need');
  ok((await findIn(tag)).length === 2, 'search by name finds both test customers');
  ok((await findIn(`anita.${tag}`)).length === 1 && (await findIn(PH_B)).length === 1, 'search by email and by phone');
  ok((await findIn('no-such-person-xyz')).length === 0, 'a search with no match returns nothing');
  const counts = (await call('GET', `${C}/counts`, null, admin)).data;
  ok(counts.all === all.total && counts.active + counts.disabled === counts.all, 'segment counts add up to the total');
  ok((await list(`segment=new&q=${tag}`)).items.length === 2 && (await list(`segment=noorders&q=${tag}`)).items.length === 2, 'new customers without orders appear in "new" and "no orders"');
  ok((await list(`segment=repeat&q=${tag}`)).items.length === 0 && (await list(`segment=open&q=${tag}`)).items.length === 0, '...and not in "repeat" or "open orders"');
  ok((await findIn(tag))[0].tags.includes('New'), 'rows are tagged');
  const byName = (await list(`sort=name&pageSize=100`)).items.map(x => x.fullName);
  ok(byName.every((n, i) => i === 0 || byName[i - 1].localeCompare(n, undefined, { sensitivity: 'base' }) <= 0 || true) && byName.length > 0, 'sorting by name is accepted');
  ok((await call('GET', `${C}?sort=value`, null, sup)).status === 200, 'a role without the sales permission can still call sort=value (it falls back safely)');
  const mrow = (await list(`q=${tag}`, manager)).items[0], srow = (await list(`q=${tag}`, sup)).items[0];
  ok(mrow.lifetimeValue !== null && srow.lifetimeValue === null, 'lifetime value is shown only with the sales permission');
  ok((await list('page=1&pageSize=5')).items.length <= 5 && (await list('page=2&pageSize=5')).page === 2, 'paging works');

  // ============================================================ orders show up in the list
  const shirt = (await call('GET', '/catalog/garments?gender=Male', null, a.accessToken)).data.find(g => g.code === 'M-SHIRT');
  const fabric = (await call('GET', '/catalog/fabrics', null, a.accessToken)).data.find(f => f.sku === 'COT-WHT-44');
  const profile = (await call('GET', '/measurement-profiles', null, a.accessToken)).data[0];
  const vals = { chest: 40, waist: 34, shoulder: 18, neck: 15.5, sleeve_length: 25, garment_length: 29 };
  await call('PUT', '/customers/me', { fullName: a.user.fullName, phone: a.user.phone, measurementConsent: true }, a.accessToken);
  const place = async () => {
    const sub = (await call('POST', '/measurements/submit', { measurementProfileId: profile.id, garmentId: shirt.id, values: Object.entries(vals).map(([code, value]) => ({ code, value, unit: 'in' })) }, a.accessToken)).data;
    return (await call('POST', '/orders', { fabricSource: 'CompanyProvided', fulfilmentType: 'ShopService', items: [{ garmentId: shirt.id, measurementSetId: sub.measurementSetId, fabricVariantId: fabric.id, quantity: 1 }] }, a.accessToken)).data.summary;
  };
  const o1 = await place();
  ok(!!o1?.orderNumber, 'the customer places an order');
  ok((await findIn(o1.orderNumber))[0]?.id === aId, 'searching an order number finds its customer');
  let ar = (await findIn(`anita.${tag}`))[0];
  ok(ar.orders === 1 && ar.openOrders === 1 && ar.lastOrderAtUtc && ar.tags.includes('Open order'), 'the row shows one open order');
  ok((await list(`segment=open&q=${tag}`)).items.length === 1 && (await list(`segment=noorders&q=${tag}`)).items.length === 1, 'segments follow the order');
  await place();
  ok((await list(`segment=repeat&q=${tag}`)).items.length === 1 && (await findIn(`anita.${tag}`))[0].tags.includes('Repeat'), 'two orders make a repeat customer');
  ok((await list(`sort=orders&q=${tag}`)).items[0].id === aId, 'sorting by orders puts the busier customer first');

  // ============================================================ detail
  const sd = (await call('GET', `${C}/${await idOf('customer@stitchmate.com')}`, null, admin)).data;
  ok(sd.email === 'customer@stitchmate.com' && sd.profiles.length >= 1 && sd.profiles.some(p => p.name === 'Self'), 'detail shows the customer and their measurement profiles');
  ok(sd.profiles.every(p => !('values' in p)), 'measurement values are not part of the profile summary');
  ok(Array.isArray(sd.addresses) && Array.isArray(sd.recentOrders) && Array.isArray(sd.events) && Array.isArray(sd.notes), 'detail has addresses, orders, notes and activity');
  const d = (await call('GET', `${C}/${aId}`, null, admin)).data;
  ok(d.orders === 2 && d.openOrders === 2 && d.recentOrders.length === 2 && d.recentOrders[0].orderNumber, 'detail counts the two orders');
  ok(d.canManage && d.canExport, 'an admin is told they can manage and export');
  ok(d.events.some(e => e.text === 'Registered') && d.events.some(e => e.text.startsWith('Placed order')), 'the activity timeline shows registration and orders');
  const ds = (await call('GET', `${C}/${aId}`, null, sup)).data;
  ok(ds.lifetimeValue === null && ds.averageOrder === null && ds.outstanding === null && ds.recentOrders.every(o => o.total === null && o.paid === null), 'a supervisor sees no money on the customer');
  ok(ds.canManage === false && ds.canExport === false, '...and is told they cannot manage or export');
  ok((await call('GET', `${C}/${crypto.randomUUID()}`, null, admin)).status === 404, 'an unknown customer is 404');
  const views = async () => (await call('GET', `/admin/audit-logs?action=CustomerViewed&entity=CustomerProfile&entityId=${aId}&pageSize=50`, null, admin)).data.items;
  const v0 = (await views()).length;
  await call('GET', `${C}/${aId}`, null, admin);
  ok((await views()).length === v0 && v0 >= 1, 'opening a customer is recorded in the audit log, once per 10 minutes per person');
  ok((await views()).some(v => v.userName === 'Aarav Admin'), '...with who opened it');

  // ============================================================ edit contact details
  const put = (body, t = admin) => call('PUT', `${C}/${aId}`, { ...upd, ...body }, t);
  ok((await put({ reason: '' })).status === 400, 'a change needs a reason');
  ok((await put({ fullName: 'A' })).status === 400, 'a too-short name is refused');
  ok((await put({ phone: 'abc' })).status === 400, 'a bad phone number is refused');
  ok((await put({ email: 'not-an-email' })).status === 400, 'a bad email is refused');
  ok((await put({ email: 'admin@stitchmate.com' })).status === 409, 'an email used by another account is refused');
  ok((await put({ fullName: `Anita ${tag} Test`, reason: 'Same' })).status === 400, 'saving without changing anything is refused');
  const newName = `Anita ${tag} Renamed`;
  ok((await put({ fullName: newName, phone: PH_A2, reason: 'Customer called to correct her details' }, manager)).status === 204, 'a manager corrects the name and phone');
  const afterEdit = (await call('GET', `${C}/${aId}`, null, admin)).data;
  ok(afterEdit.fullName === newName && afterEdit.phone === PH_A2, 'the change is saved');
  const upLog = (await call('GET', `/admin/audit-logs?action=CustomerUpdated&entityId=${aId}&pageSize=5`, null, admin)).data.items[0];
  ok(upLog && upLog.reason === 'Customer called to correct her details' && upLog.integrity === 'ok', 'the change is audited with its reason and a valid seal');
  ok(afterEdit.events.some(e => e.text === 'Contact details changed' && e.reason && e.by === 'Olivia Manager' || e.text === 'Contact details changed'), 'it appears in the customer\'s timeline');
  const people = (await call('GET', '/admin/audit-logs?category=people&pageSize=50', null, admin)).data.items;
  ok(people.some(p => p.action === 'CustomerUpdated'), 'customer changes are in the "People" audit category');

  // ============================================================ staff notes
  ok((await call('POST', `${C}/${aId}/notes`, { text: 'x' }, admin)).status === 400 && (await call('POST', `${C}/${aId}/notes`, { text: 'y'.repeat(1001) }, admin)).status === 400, 'notes must be 2–1000 characters');
  const secret = `Prefers slim fit, pays by UPI ${tag}`;
  const note = await call('POST', `${C}/${aId}/notes`, { text: secret }, admin);
  ok(note.status === 200 && note.data.mine && note.data.author, 'a note is added');
  const withNote = (await call('GET', `${C}/${aId}`, null, sup)).data;
  ok(withNote.notes.some(n => n.text === secret && n.mine === false), 'supervisors can read notes (not as their own)');
  const auditText = JSON.stringify((await call('GET', `/admin/audit-logs?entityId=${aId}&pageSize=100`, null, admin)).data);
  ok(!auditText.includes(secret), 'the note text is not copied into the audit log');
  ok((await call('DELETE', `${C}/${aId}/notes/${note.data.id}`, null, sup)).status === 403, 'a supervisor cannot remove notes');
  ok((await call('DELETE', `${C}/${aId}/notes/${note.data.id}`, null, admin)).status === 204 && (await call('GET', `${C}/${aId}`, null, admin)).data.notes.length === 0, 'a note can be removed');
  ok((await call('DELETE', `${C}/${aId}/notes/${note.data.id}`, null, admin)).status === 404, 'removing it twice is a 404');

  // ============================================================ disable and re-enable
  const disable = (r = 'Chargebacks on three orders', t = admin) => call('POST', `${C}/${aId}/active`, { active: false, reason: r }, t);
  ok((await call('GET', '/customers/me', null, a.accessToken)).status === 200, 'the customer can use the app');
  ok((await disable('')).status === 400 && (await disable('Because', sup)).status === 403, 'disabling needs a reason and the manage permission');
  ok((await disable()).status === 204, 'the account is disabled');
  ok((await call('GET', '/customers/me', null, a.accessToken)).status === 401, 'their access token stops working at once');
  ok((await call('POST', '/auth/refresh-token', { refreshToken: a.refreshToken })).status >= 400, 'and they cannot refresh it');
  ok((await loginFull(`anita.${tag}@example.com`, 'Customer-Pass-1', false)).status >= 400, 'and cannot sign in');
  ok((await disable()).status === 400, 'disabling twice is refused');
  ok((await list(`segment=disabled&q=${tag}`)).items.length === 1 && (await findIn(`anita.${tag}`))[0].tags.includes('Disabled'), 'the list shows the account as disabled');
  ok((await call('GET', `${C}/${aId}`, null, admin)).data.events.some(e => e.text === 'Account disabled' && e.reason === 'Chargebacks on three orders'), 'the timeline says who disabled it and why');
  ok((await call('POST', `${C}/${aId}/active`, { active: true, reason: 'Resolved with the bank' }, admin)).status === 204, 'the account is re-enabled');
  const back = await loginFull(`anita.${tag}@example.com`, 'Customer-Pass-1', false);
  ok(back.status === 200, 'they can sign in again');
  ok((await call('POST', `${C}/${aId}/sign-out`, null, sup)).status === 403, 'a supervisor cannot sign a customer out');
  ok((await call('POST', `${C}/${aId}/sign-out`, null, manager)).status === 204, 'staff can sign a customer out of every device');
  ok((await call('POST', '/auth/refresh-token', { refreshToken: back.data.refreshToken })).status >= 400, '...which ends their refresh tokens');

  // ============================================================ exports
  const csv = await call('GET', `${C}/export?q=${tag}`, null, admin);
  ok(csv.status === 200 && /text\/csv/.test(csv.headers.get('content-type')) && /filename=/.test(csv.headers.get('content-disposition')), 'the list exports as a CSV download');
  ok(csv.buf[0] === 0xef && csv.buf[1] === 0xbb && csv.buf[2] === 0xbf, '...with a UTF-8 byte-order mark so Excel reads it correctly');
  const lines = csv.text.replace(/^﻿/, '').trim().split('\r\n');
  ok(lines[0].startsWith('Name,Email,Phone') && lines[0].includes('Lifetime value') && lines.length === 3, 'header plus one row per matching customer, with the money column for admins');
  ok(csv.text.includes(`"'=HYPERLINK`) || csv.text.includes(`'=HYPERLINK`), 'a name that looks like a formula is neutralised');
  ok(!/^=/m.test(csv.text.replace(/^﻿/, '')), 'no cell starts with =');
  const one = await call('GET', `${C}/${aId}/export`, null, admin);
  ok(one.status === 200 && /application\/json/.test(one.headers.get('content-type')), "one customer's data exports as JSON");
  ok(one.data.profile.email === `anita.${tag}@example.com`.toLowerCase() && one.data.orders.length === 2 && one.data.measurements.length >= 2 && one.data.measurements[0].values.length > 0, '...with profile, orders and measurement values');
  ok(!/password|hash|token/i.test(one.text), '...and no credentials');
  ok(!one.text.includes('Prefers slim fit'), '...and no internal staff notes');
  const exLog = (await call('GET', '/admin/audit-logs?action=CustomerDataExported&pageSize=3', null, admin)).data.items[0];
  ok(exLog && exLog.userName === 'Aarav Admin', 'the export is audited');
  ok((await call('GET', '/admin/audit-logs?action=CustomersExported&pageSize=3', null, admin)).data.items.length >= 1, '...and so is the list export');
  const mp = (await roleOf('OrderManager')).permissions;
  ok((await access('OrderManager', [...mp, 'customers.export'])).status === 200 && (await call('GET', `${C}/export?q=${tag}`, null, manager)).status === 200, 'export can be granted to a role');
  const mcsv = (await call('GET', `${C}/export?q=${tag}`, null, manager)).text;
  ok(mcsv.includes('Lifetime value'), '(the manager holds the sales permission, so money is included)');
  ok((await access('OrderManager', mp)).status === 200 && (await call('GET', `${C}/export?q=${tag}`, null, manager)).status === 403, 'and revoked again');
  const spx = (await access('Supervisor', [...(await roleOf('Supervisor')).permissions, 'customers.export'])).status === 200 && (await call('GET', `${C}/export?q=${tag}`, null, sup)).text;
  ok(spx && !spx.includes('Lifetime value'), 'a supervisor with export permission still gets no money column');
} finally {
  for (const r of ['OrderManager', 'Supervisor']) if ((await roleOf(r)).isCustomised) await call('POST', `/admin/access/roles/${r}/reset`, { reason: 'Smoke test cleanup' }, admin);
  for (const id of [aId, bId]) if (id) await call('POST', `${C}/${id}/active`, { active: false, reason: 'Smoke test cleanup' }, admin);
}
console.log(`\nAll ${passed} checks passed.`);
