// Roles & permissions: endpoints are guarded by what a role may do, admins can change it live, and every change is validated and audited.
const BASE = (process.argv[2] ?? 'http://localhost:5033') + '/api/v1';
let passed = 0;
const ok = (c, m) => { if (!c) { console.error('✗ FAIL:', m); process.exit(1); } passed++; console.log('✓', m); };
async function call(method, path, body, token) {
  const r = await fetch(BASE + path, { method, headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: 'Bearer ' + token } : {}) }, body: body ? JSON.stringify(body) : undefined });
  const text = await r.text(); let data; try { data = text ? JSON.parse(text) : null; } catch { data = text; }
  return { status: r.status, data };
}
const loginFull = async (e, p, staff) => (await call('POST', staff ? '/auth/staff/login' : '/auth/login', { email: e, password: p }));
const login = async (e, p, staff) => (await loginFull(e, p, staff)).data.accessToken;

const admin = await login('admin@stitchmate.com', 'Admin@123', true);
const managerLogin = await loginFull('manager@stitchmate.com', 'Manager@123', true);
const manager = managerLogin.data.accessToken;
const sup = await login('supervisor@stitchmate.com', 'Super@123', true);
const inv = await login('inventory@stitchmate.com', 'Stock@123', true);
const prod = await login('production@stitchmate.com', 'Prod@123', true);
const qc = await login('quality@stitchmate.com', 'Quality@123', true);
const tailor = await login('tailor@stitchmate.com', 'Tailor@123', true);
const custLogin = await loginFull('customer@stitchmate.com', 'Customer@123', false);
const cust = custLogin.data.accessToken;
const A = '/admin/access';
const overview = async () => (await call('GET', `${A}/roles`, null, admin)).data;
const role = async name => (await overview()).roles.find(r => r.role === name);
const setRole = (name, perms, reason = 'Smoke test') => call('PUT', `${A}/roles/${name}`, { permissions: perms, reason }, admin);
const reset = async name => { if ((await role(name)).isCustomised) await call('POST', `${A}/roles/${name}/reset`, { reason: 'Smoke test cleanup' }, admin); };
const sleep = ms => new Promise(r => setTimeout(r, ms));

for (const r of ['OrderManager', 'Supervisor', 'InventoryStaff']) await reset(r);   // a failed earlier run must not leave changes behind
const createdIds = [];
try {
  // ============================================================ who may manage roles
  ok((await call('GET', `${A}/roles`, null, admin)).status === 200, 'admin can open roles & permissions');
  for (const [n, t] of [['manager', manager], ['supervisor', sup], ['inventory', inv], ['assistant tailor', tailor], ['customer', cust]])
    ok([401, 403].includes((await call('GET', `${A}/roles`, null, t)).status), `${n} cannot open roles & permissions`);
  ok((await call('GET', `${A}/roles`)).status === 401, 'signed-out callers are refused');
  ok((await call('PUT', `${A}/roles/Supervisor`, { permissions: [], reason: 'x y z' }, manager)).status === 403, 'a manager cannot change a role');

  // ============================================================ catalogue and defaults
  const ov = await overview();
  const all = ov.modules.flatMap(m => m.permissions);
  ok(all.length >= 30 && ov.modules.length >= 8, `catalogue lists ${all.length} permissions in ${ov.modules.length} modules`);
  ok(all.find(p => p.key === 'staff.manage')?.adminOnly && all.find(p => p.key === 'roles.manage')?.adminOnly, 'staff and role management are flagged admin-only');
  const adm = ov.roles.find(r => r.role === 'Admin');
  ok(adm.kind === 'admin' && adm.permissions.length === all.length, 'Admin holds every permission');
  ok(ov.roles.find(r => r.role === 'AssistantTailor').kind === 'fixed', 'Assistant tailor is fixed and outside the matrix');
  const defaultsConsistent = ov.roles.filter(r => r.kind === 'configurable').every(r => r.defaults.every(k => (all.find(p => p.key === k).needs ?? []).every(n => r.defaults.includes(n))));
  ok(defaultsConsistent, 'every default role satisfies its permissions\' prerequisites');
  ok(ov.roles.every(r => r.members.every(m => m.email)) && ov.roles.find(r => r.role === 'OrderManager').members.length >= 1, 'roles list their members');
  ok(Array.isArray(managerLogin.data.user.permissions) && managerLogin.data.user.permissions.includes('orders.quote') && !managerLogin.data.user.permissions.includes('catalog.manage'), 'sign-in returns the staff member\'s permissions');
  ok(custLogin.data.user.permissions == null, 'customers get no permission list');
  const me = await call('GET', `${A}/me`, null, manager);
  ok(me.status === 200 && me.data.role === 'OrderManager' && me.data.permissions.includes('dashboard.view'), '"my access" endpoint reports the live permissions');
  ok([401, 403].includes((await call('GET', `${A}/me`, null, cust)).status), 'customers cannot call the staff access endpoint');

  // ============================================================ default behaviour is unchanged
  const code = async (p, t) => (await call('GET', p, null, t)).status;
  ok(await code('/admin/dashboard', manager) === 200 && await code('/admin/dashboard', sup) === 200, 'manager and supervisor open the dashboard');
  ok(await code('/admin/dashboard', inv) === 403 && await code('/admin/dashboard', prod) === 403 && await code('/admin/dashboard', qc) === 403, 'inventory, production and QC do not');
  ok(await code('/admin/staff', manager) === 403 && await code('/admin/staff', admin) === 200, 'staff list is admin-only');
  ok(await code('/admin/audit-logs?pageSize=5', manager) === 403 && await code('/admin/audit-logs?pageSize=5', admin) === 200, 'audit log is admin-only by default');
  ok(await code('/admin/settings', sup) === 403 && await code('/admin/notification-templates', sup) === 403, 'settings and templates are admin-only by default');
  ok(await code('/admin/fabric/stock', inv) === 200, 'inventory staff can open fabric stock (previously blocked by a stricter class rule)');
  ok(await code('/admin/customers', prod) === 403 && await code('/admin/customers', manager) === 200, 'customer list: managers yes, production tailors no');
  ok(await code('/production/qc-queue', qc) === 200 && await code('/production/qc-queue', manager) === 403, 'QC queue: quality checkers yes, managers no');
  ok(await code('/production/tasks', prod) === 200, 'production tailors see production tasks');
  ok(await code('/admin/measurement-reviews', sup) === 404 && await code('/admin/measurement-reviews', inv) === 404, 'there is no measurement review queue any more');
  ok(await code('/orders?pageSize=5', inv) === 200 && await code('/orders?pageSize=5', tailor) === 403, 'orders list: staff yes, assistant tailors no');
  ok((await call('GET', '/orders/mine', null, manager)).status === 403, 'customer-only endpoints stay closed to staff');
  const keysOf = async t => (await call('GET', '/admin/reports', null, t)).data.map(r => r.key);
  const mk = await keysOf(manager), sk = await keysOf(sup), ik = await keysOf(inv), qk = await keysOf(qc);
  ok(mk.includes('sales') && !sk.includes('sales') && sk.includes('ageing'), 'reports: sales for managers only, operational for supervisors');
  ok(ik.join() === 'inventory' && qk.join() === 'production', 'reports: inventory staff see inventory only, QC sees production only');
  ok((await call('GET', '/admin/reports/sales', null, sup)).status === 403, 'a report outside your permissions is refused when run directly');

  // ============================================================ validation
  const sp = (await role('Supervisor')).permissions;
  ok((await setRole('Admin', ['orders.view'])).status === 400, 'Admin permissions cannot be reduced');
  ok((await setRole('AssistantTailor', ['orders.view'])).status === 400, 'the fixed field role cannot be given permissions');
  ok((await setRole('Supervisor', [...sp, 'staff.manage'])).status === 400, 'staff management cannot be delegated');
  ok((await setRole('Supervisor', [...sp, 'roles.manage'])).status === 400, 'role management cannot be delegated');
  ok((await setRole('Supervisor', [...sp, 'made.up'])).status === 400, 'unknown permissions are refused');
  ok((await setRole('Supervisor', ['orders.quote'])).status === 400, 'a permission without its prerequisite is refused');
  ok((await setRole('Supervisor', sp, 'ok')).status === 400, 'a reason of at least 3 characters is required, and no-change saves are refused');
  ok((await setRole('Supervisor', [...sp, 'audit.view'], '')).status === 400, 'a change without a reason is refused');
  ok((await call('PUT', `${A}/roles/Nonsense`, { permissions: [], reason: 'xxx' }, admin)).status === 400, 'an unknown role is refused');

  // ============================================================ granting takes effect immediately
  ok(await code('/admin/audit-logs?pageSize=5', sup) === 403, 'supervisor starts without audit access');
  const g = await setRole('Supervisor', [...sp, 'audit.view'], 'Supervisor reviews activity');
  ok(g.status === 200 && g.data.roles.find(r => r.role === 'Supervisor').isCustomised, 'granting audit.view to supervisors saved and marked as customised');
  ok(await code('/admin/audit-logs?pageSize=5', sup) === 200, 'the supervisor can open the audit log straight away (no new sign-in)');
  ok((await call('GET', `${A}/me`, null, sup)).data.permissions.includes('audit.view'), '"my access" reflects the grant');
  ok(await code('/admin/settings', sup) === 403, 'other admin areas remain closed');

  // ============================================================ revoking takes effect immediately
  const mp = (await role('OrderManager')).permissions;
  const noDash = mp.filter(k => k !== 'dashboard.view');
  ok((await setRole('OrderManager', noDash, 'Dashboard moved to supervisors')).status === 200, 'dashboard removed from order managers');
  ok(await code('/admin/dashboard', manager) === 403, 'the manager loses the dashboard straight away');
  ok((await call('GET', `${A}/me`, null, manager)).data.permissions.every(k => k !== 'dashboard.view'), '"my access" reflects the revoke');
  const noQuote = mp.filter(k => k !== 'orders.view');
  ok((await setRole('OrderManager', noQuote)).status === 400, 'removing orders.view while quote/payment remain is refused');
  const noRefund = [...mp.filter(k => k !== 'orders.cancel')];
  ok((await setRole('OrderManager', noRefund, 'Cancellations go through the owner')).status === 200, 'cancel removed from order managers');
  const someOrder = (await call('GET', '/orders?pageSize=1', null, admin)).data.items[0];
  ok((await call('POST', `/orders/${someOrder.id}/cancel`, { reason: 'test' }, manager)).status === 403, 'a manager without orders.cancel cannot cancel');

  // reports follow the matrix
  const sp2 = (await role('Supervisor')).permissions.filter(k => k !== 'reports.view');
  await setRole('Supervisor', sp2, 'No operational reports');
  ok(!(await keysOf(sup)).includes('ageing') && (await call('GET', '/admin/reports/ageing', null, sup)).status === 403, 'removing reports.view hides and blocks the operational reports');

  // ============================================================ reset
  const rs = await call('POST', `${A}/roles/OrderManager/reset`, { reason: 'Back to defaults' }, admin);
  ok(rs.status === 200 && !rs.data.roles.find(r => r.role === 'OrderManager').isCustomised, 'reset restores the default permissions');
  ok(await code('/admin/dashboard', manager) === 200, 'the manager has the dashboard again');
  ok((await call('POST', `${A}/roles/OrderManager/reset`, { reason: 'Again' }, admin)).status === 400, 'resetting an unchanged role says so');
  ok((await call('POST', `${A}/roles/Admin/reset`, { reason: 'Nope nope' }, admin)).status === 400, 'Admin cannot be reset');
  // saving the default set removes the override
  const same = await setRole('Supervisor', (await role('Supervisor')).defaults, 'Back to default set');
  ok(same.status === 200 && !same.data.roles.find(r => r.role === 'Supervisor').isCustomised, 'saving exactly the default set clears the customisation');

  // ============================================================ audit trail
  const audit = (await call('GET', '/admin/audit-logs?category=people&pageSize=40', null, admin)).data.items;
  const chg = audit.filter(a => a.action === 'RolePermissionsChanged');
  ok(chg.length >= 4 && chg.every(a => a.reason && a.userName), 'every permission change is audited with a reason and the admin\'s name');
  ok(audit.some(a => a.action === 'RolePermissionsReset'), 'resets are audited');
  ok(chg.every(a => a.integrity === "ok"), "every entry is sealed and verifies");

  // ============================================================ moving people between roles
  const email = `role.test.${Date.now()}@stitchmate.com`;
  const created = await call('POST', '/admin/staff', { fullName: 'Role Test Manager', email, phone: '+91 9000000077', password: 'Initial-Pass-123', role: 'OrderManager' }, admin);
  ok(created.status === 200, 'temporary order manager created');
  createdIds.push(created.data.id);
  const tl = await loginFull(email, 'Initial-Pass-123', true);
  const tmp = tl.data.accessToken;
  ok(await code('/admin/dashboard', tmp) === 200, 'the new manager can open the dashboard');
  const meId = (await call('GET', '/admin/staff', null, admin)).data.find(s => s.email === email).id;
  ok((await call('PUT', `${A}/staff/${meId}/role`, { role: 'InventoryStaff', reason: '' }, admin)).status === 400, 'a role change needs a reason');
  ok((await call('PUT', `${A}/staff/${meId}/role`, { role: 'AssistantTailor', reason: 'Not allowed' }, admin)).status === 400, 'people cannot be moved into the field role here');
  ok((await call('PUT', `${A}/staff/${meId}/role`, { role: 'Customer', reason: 'Not allowed' }, admin)).status === 400, 'nor into the customer role');
  ok((await call('PUT', `${A}/staff/${meId}/role`, { role: 'OrderManager', reason: 'Same role' }, admin)).status === 400, 'a no-op role change is refused');
  const adminId = (await call('GET', '/admin/staff', null, admin)).data.find(s => s.email === 'admin@stitchmate.com').id;
  ok((await call('PUT', `${A}/staff/${adminId}/role`, { role: 'Supervisor', reason: 'Trying to demote myself' }, admin)).status === 400, 'admins cannot change their own role');
  ok((await call('PUT', `${A}/staff/${meId}/role`, { role: 'InventoryStaff', reason: 'Moved to the stores' }, manager)).status === 403, 'only roles.manage holders can change roles');
  const mv = await call('PUT', `${A}/staff/${meId}/role`, { role: 'InventoryStaff', reason: 'Moved to the stores' }, admin);
  ok(mv.status === 204, 'role changed to inventory staff');
  ok(await code('/admin/dashboard', tmp) === 403, 'their existing token loses manager access immediately (no waiting for it to expire)');
  ok(await code('/admin/fabric/stock', tmp) === 200, '...and gains inventory access immediately');
  ok((await call('POST', '/auth/refresh-token', { refreshToken: tl.data.refreshToken })).status >= 400, 'their old sessions are ended so they sign in again with the new role');
  const re = await loginFull(email, 'Initial-Pass-123', true);
  ok(re.data.user.role === 'InventoryStaff' && re.data.user.permissions.includes('fabric.manage'), 'signing in again returns the new role and permissions');
  const rc = (await call('GET', '/admin/audit-logs?action=StaffRoleChanged&pageSize=5', null, admin)).data.items[0];
  ok(rc && rc.reason === 'Moved to the stores', 'the role change is audited with its reason');
  const members = (await role('InventoryStaff')).members;
  ok(members.some(m => m.email === email), 'the person now appears under their new role');

  // deactivation also bites at once
  ok((await call('PUT', `/admin/staff/${meId}`, { fullName: 'Role Test Manager', phone: '+91 9000000077', isActive: false }, admin)).status === 204, 'account deactivated');
  ok([401, 403].includes(await code('/admin/fabric/stock', re.data.accessToken)), 'a deactivated account is refused straight away, even with a valid token');

  // ============================================================ the field and customer apps are unaffected
  ok((await call('GET', '/assistant-tailor/assignments', null, tailor)).status === 200, 'assistant tailor field endpoints still work');
  ok((await call('GET', '/orders/mine', null, cust)).status === 200, 'customer endpoints still work');
} finally {
  for (const r of ['OrderManager', 'Supervisor', 'InventoryStaff', 'ProductionTailor', 'QualityChecker']) await reset(r);
  for (const id of createdIds) await call('PUT', `/admin/staff/${id}`, { fullName: 'Role Test Manager', phone: '+91 9000000077', isActive: false }, admin);
  console.log('(role permissions restored to defaults)');
}
console.log(`\nAll ${passed} checks passed.`);
