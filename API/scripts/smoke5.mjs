// Catalogue image smoke test: admin-only upload, visible to signed-in users, replace/clear cleanup. Works with any storage provider.
const BASE = (process.argv[2] ?? 'http://localhost:5033') + '/api/v1';
let passed = 0;
const ok = (c, m) => { if (!c) { console.error('✗ FAIL:', m); process.exit(1); } passed++; console.log('✓', m); };
async function call(method, path, body, token) {
  const r = await fetch(BASE + path, { method, headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: 'Bearer ' + token } : {}) }, body: body ? JSON.stringify(body) : undefined });
  const text = await r.text(); let data; try { data = text ? JSON.parse(text) : null; } catch { data = text; }
  return { status: r.status, data };
}
const login = async (e, p, staff) => (await call('POST', staff ? '/auth/staff/login' : '/auth/login', { email: e, password: p })).data.accessToken;
const upload = async (token, bytes) => {
  const fd = new FormData(); fd.append('kind', 'CatalogImage'); fd.append('file', new Blob([bytes]), 'g.jpg');
  const r = await fetch(BASE + '/attachments', { method: 'POST', headers: token ? { Authorization: 'Bearer ' + token } : {}, body: fd });
  const t = await r.text(); let data; try { data = JSON.parse(t); } catch { data = t; } return { status: r.status, data };
};
const be16 = n => [(n >> 8) & 255, n & 255];
const mkJpeg = tag => { const sos = Buffer.from([3, 1, 0, 2, 0x11, 3, 0x11, 0, 0x3f, 0]); return Buffer.concat([Buffer.from([0xff, 0xd8]), Buffer.from([0xff, 0xda, ...be16(sos.length + 2)]), sos, Buffer.from('PIXELS-' + tag), Buffer.from([0xff, 0xd9])]); };

const admin = await login('admin@stitchmate.com', 'Admin@123', true);
const manager = await login('manager@stitchmate.com', 'Manager@123', true);
const tailor = await login('tailor@stitchmate.com', 'Tailor@123', true);
const cust = await login('customer@stitchmate.com', 'Customer@123', false);

ok((await upload(manager, mkJpeg('a'))).status === 403, 'only admins can upload catalogue images (manager rejected)');
ok((await upload(cust, mkJpeg('a'))).status === 403, 'customers cannot upload catalogue images');
const img1 = await upload(admin, mkJpeg('one'));
ok(img1.status === 200 && img1.data.kind === 'CatalogImage' && img1.data.orderId === null, 'admin uploads a catalogue image (no order needed)');

const garment = (await call('GET', '/admin/catalog/garments', null, admin)).data.find(g => g.code === 'M-SHIRT');
const save = (imageId) => call('PUT', `/admin/catalog/garments/${garment.id}`, { categoryId: garment.categoryId, code: garment.code, name: garment.name, description: garment.description, imageId, baseStitchingPrice: garment.baseStitchingPrice, estimatedDays: garment.estimatedDays, isActive: true }, admin);
ok((await save(img1.data.id)).status === 200, 'image attached to a garment');
const seen = (await call('GET', '/catalog/garments?gender=Male', null, cust)).data.find(g => g.code === 'M-SHIRT');
ok(seen.imageId === img1.data.id, 'customers see the image id in the catalogue');
const url = (await call('GET', `/attachments/${img1.data.id}/url`, null, cust));
ok(url.status === 200, 'any signed-in user (customer) can get a link to a catalogue image');
ok((await call('GET', `/attachments/${img1.data.id}/url`, null, tailor)).status === 200, 'assistant tailor can view it too');
const bytes = Buffer.from(await (await fetch(url.data.url)).arrayBuffer());
ok(bytes.includes('PIXELS-one'), 'image bytes are served from storage');

const img2 = await upload(admin, mkJpeg('two'));
ok((await save(img2.data.id)).status === 200, 'replacing the image works');
ok((await call('GET', `/attachments/${img1.data.id}/url`, null, admin)).status === 404, 'the replaced image is removed from storage and the database');
ok((await save(img2.data.id)).status === 200 && (await call('GET', `/attachments/${img2.data.id}/url`, null, admin)).status === 200, 'saving without changing the image keeps it');
ok((await call('POST', '/admin/catalog/garments', { categoryId: garment.categoryId, code: 'T-IMG', name: 'Bad', imageId: '00000000-0000-0000-0000-000000000009', baseStitchingPrice: 1, estimatedDays: 1, isActive: true }, admin)).status === 400, 'unknown image id rejected');
ok((await save(null)).status === 200 && (await call('GET', `/attachments/${img2.data.id}/url`, null, admin)).status === 404, 'clearing the image deletes it');

const health = await call('GET', '/admin/storage/health', null, admin);
ok(health.status === 200 && health.data.publicAccessDisabled === true, `storage health OK (${health.data.provider}, public access disabled)`);
ok((await call('GET', '/admin/storage/health', null, manager)).status === 403, 'storage health is admin-only');
console.log(`\nAll ${passed} checks passed.`);
