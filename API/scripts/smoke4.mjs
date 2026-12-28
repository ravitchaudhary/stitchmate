// Photo upload smoke test: validation, metadata stripping, authorization, signed links, linking rules.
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
const upload = async (token, kind, orderId, bytes, name = 'p.jpg') => {
  const fd = new FormData(); fd.append('kind', kind); fd.append('orderId', orderId); fd.append('file', new Blob([bytes]), name);
  const r = await fetch(BASE + '/attachments', { method: 'POST', headers: token ? { Authorization: 'Bearer ' + token } : {}, body: fd });
  const t = await r.text(); let data; try { data = JSON.parse(t); } catch { data = t; } return { status: r.status, data };
};
const be16 = n => [(n >> 8) & 255, n & 255];

// A minimal JPEG whose EXIF segment carries a fake GPS secret.
const exif = Buffer.concat([Buffer.from('Exif\0\0'), Buffer.from('GPSSECRET-12.97N-77.59E')]);
const jfif = Buffer.from('JFIF\0\x01\x01\0\0\x01\0\x01\0\0');
const sosHdr = Buffer.from([3, 1, 0, 2, 0x11, 3, 0x11, 0, 0x3f, 0]);
const jpeg = Buffer.concat([Buffer.from([0xff, 0xd8]), Buffer.from([0xff, 0xe0, ...be16(jfif.length + 2)]), jfif, Buffer.from([0xff, 0xe1, ...be16(exif.length + 2)]), exif,
  Buffer.from([0xff, 0xda, ...be16(sosHdr.length + 2)]), sosHdr, Buffer.from('ENTROPYDATA-1234567890'), Buffer.from([0xff, 0xd9])]);
// A minimal PNG with a tEXt chunk holding a secret (CRCs are not validated by the sanitizer).
const chunk = (type, data) => Buffer.concat([Buffer.from([(data.length >>> 24) & 255, (data.length >> 16) & 255, (data.length >> 8) & 255, data.length & 255]), Buffer.from(type), data, Buffer.alloc(4)]);
const png = Buffer.concat([Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]), chunk('IHDR', Buffer.alloc(13)), chunk('tEXt', Buffer.from('Comment\0PNGSECRET-location')), chunk('IDAT', Buffer.from('pixels')), chunk('IEND', Buffer.alloc(0))]);

const cust = await login('customer@stitchmate.com', 'Customer@123', false);
const admin = await login('admin@stitchmate.com', 'Admin@123', true);
const manager = await login('manager@stitchmate.com', 'Manager@123', true);
const tailor = await login('tailor@stitchmate.com', 'Tailor@123', true);
const tailor2 = await login('tailor2@stitchmate.com', 'Tailor@123', true);
const otherCust = (await call('POST', '/auth/register', { fullName: 'Other Person', email: `other${Date.now()}@test.com`, phone: '+91 9000000002', password: 'Passw0rd!x' })).data.accessToken;

// Order with the customer's own fabric so a handover can be recorded.
const shirt = (await call('GET', '/catalog/garments?gender=Male', null, cust)).data.find(g => g.code === 'M-SHIRT');
const profile = (await call('GET', '/measurement-profiles', null, cust)).data[0];
const vals = { chest: 40, waist: 34, shoulder: 18, neck: 15.5, sleeve_length: 25, garment_length: 29 };
const sub = (await call('POST', '/measurements/submit', { measurementProfileId: profile.id, garmentId: shirt.id, values: Object.entries(vals).map(([code, value]) => ({ code, value, unit: 'in' })) }, cust)).data;
const orderId = (await call('POST', '/orders', { fabricSource: 'CustomerProvided', fulfilmentType: 'ShopService', items: [{ garmentId: shirt.id, measurementSetId: sub.measurementSetId, customerFabricWidthInches: 44, quantity: 1 }] }, cust)).data.summary.id;
const t1 = (await call('GET', '/admin/tailors', null, admin)).data.find(t => t.fullName === 'Ravi Assistant');
const start = new Date(Date.now() + 86400000 * (700 + Math.floor(Math.random() * 300))); start.setUTCHours(9, 0, 0, 0);
const visitId = (await call('POST', '/admin/visits/assign', { orderId, assistantTailorId: t1.id, scheduledStartUtc: start, scheduledEndUtc: new Date(start.getTime() + 3600000) }, manager)).data.id;

// --- permissions & validation before/after the visit starts
ok((await upload(tailor, 'HandoverItem', orderId, jpeg)).status === 403, 'tailor cannot upload before the visit is active');
await call('POST', `/visits/${visitId}/status`, { status: 'Accepted' }, tailor);
await call('POST', `/visits/${visitId}/arrive`, null, tailor);
ok((await upload(cust, 'HandoverItem', orderId, jpeg)).status === 403, 'customers cannot upload staff photo types');
ok((await upload(tailor2, 'HandoverItem', orderId, jpeg)).status === 403, 'unassigned tailor cannot upload');
ok((await upload(undefined, 'HandoverItem', orderId, jpeg)).status === 401, 'anonymous upload rejected');
ok((await upload(tailor, 'QualityDefect', orderId, jpeg)).status === 403, 'tailor cannot upload quality-defect photos');
ok((await upload(tailor, 'HandoverItem', orderId, Buffer.from('<?php echo 1; ?> not an image at all, just text')) ).status === 415, 'non-image content rejected by file signature');
ok((await upload(tailor, 'HandoverItem', orderId, Buffer.from('<?php echo 1; ?> not an image at all'), 'evil.jpg')).status === 415, 'renaming a file to .jpg does not bypass validation');
ok((await upload(tailor, 'HandoverItem', orderId, Buffer.concat([Buffer.from([0xff, 0xd8, 0xff]), Buffer.alloc(11 * 1024 * 1024, 1)]))).status === 413, 'oversized image rejected (413)');
ok((await upload(tailor, 'HandoverItem', orderId, Buffer.from([0xff, 0xd8, 0xff, 0xe1, 0xff, 0xff, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12]))).status === 400, 'truncated/corrupt JPEG rejected');
await call('POST', `/visits/${visitId}/start`, null, tailor);

// --- upload, EXIF stripping, signed links
const up = await upload(tailor, 'HandoverItem', orderId, jpeg);
ok(up.status === 200 && up.data.contentType === 'image/jpeg', 'JPEG uploaded after the visit starts');
const u1 = (await call('GET', `/attachments/${up.data.id}/url`, null, tailor)).data;
const got = await fetch(u1.url);
const bytes = Buffer.from(await got.arrayBuffer());
ok(got.status === 200 && got.headers.get('content-type') === 'image/jpeg' && got.headers.get('x-content-type-options') === 'nosniff', 'signed link serves the photo (no auth header needed)');
ok(!bytes.includes('GPSSECRET') && bytes.includes('JFIF') && bytes.includes('ENTROPYDATA') && bytes[0] === 0xff && bytes[1] === 0xd8, 'EXIF/GPS metadata stripped, image data intact');
const png1 = await upload(tailor, 'MeasurementEvidence', orderId, png, 'x.png');
const pb = Buffer.from(await (await fetch((await call('GET', `/attachments/${png1.data.id}/url`, null, tailor)).data.url)).arrayBuffer());
ok(png1.status === 200 && !pb.includes('PNGSECRET') && pb.includes('pixels') && pb.includes('IEND'), 'PNG text/EXIF chunks stripped, pixels intact');
ok((await fetch(u1.url.replace(/sig=[0-9a-f]+/, 'sig=' + '0'.repeat(64)))).status === 401, 'forged link signature rejected');
ok((await fetch(u1.url.replace(/exp=\d+/, 'exp=' + (Math.floor(Date.now() / 1000) + 99999)))).status === 401, 'extending a link expiry invalidates it');
ok((await fetch(`${BASE}/attachments/${up.data.id}/content`)).status === 401, 'content without link or token is rejected');
ok((await fetch(`${BASE}/attachments/${up.data.id}/content`, { headers: { Authorization: 'Bearer ' + tailor } })).status === 200, 'bearer token with access also works');

// --- who may view
ok((await call('GET', `/attachments/${up.data.id}/url`, null, tailor2)).status === 403, 'unassigned tailor cannot view');
ok((await call('GET', `/attachments/${up.data.id}/url`, null, otherCust)).status === 403, "another customer cannot view someone else's photo");
ok((await call('GET', `/attachments/${up.data.id}/url`, null, cust)).status === 200, 'order owner can view');
ok((await call('GET', `/attachments/${up.data.id}/url`, null, admin)).status === 200, 'admin can view');

// --- linking rules
const wrongKind = await call('POST', `/visits/${visitId}/fabric-handover`, { items: [{ description: 'Blue cotton', quantity: 2, unit: 'm', condition: 'Good', photoId: png1.data.id }] }, tailor);
ok(wrongKind.status === 400, 'a photo of the wrong type cannot be attached to a handover item');
ok((await call('POST', `/visits/${visitId}/fabric-handover`, { items: [{ description: 'Blue cotton', quantity: 2, unit: 'm', condition: 'Good', photoId: '00000000-0000-0000-0000-000000000001' }] }, tailor)).status === 400, 'unknown photo id rejected');
const ho = await call('POST', `/visits/${visitId}/fabric-handover`, { items: [{ description: 'Blue cotton', quantity: 2, unit: 'm', condition: 'Slightly worn', photoId: up.data.id }] }, tailor);
ok(ho.status === 200 && ho.data.items[0].photoId === up.data.id, 'handover item stores its photo');
ok((await call('GET', `/fabric-handovers/${ho.data.id}/receipt`, null, cust)).data.items[0].photoId === up.data.id, 'customer sees the photo reference on the receipt');
ok((await call('DELETE', `/attachments/${up.data.id}`, null, tailor)).status === 403, 'a photo attached to a record cannot be deleted by its uploader');

const itemId = (await call('GET', `/visits/${visitId}`, null, tailor)).data.items[0].orderItemId;
const corr = await call('POST', `/visits/${visitId}/measurements/corrections`, { orderItemId: itemId, fields: [{ code: 'chest', value: 41, unit: 'in', status: 'Corrected', reason: 'Re-measured', photoId: png1.data.id }] }, tailor);
ok(corr.status === 200 && corr.data.values.find(v => v.code === 'chest').photoId === png1.data.id, 'measurement correction stores its evidence photo');

const spare = await upload(tailor, 'HandoverItem', orderId, jpeg);
ok((await call('DELETE', `/attachments/${spare.data.id}`, null, tailor2)).status === 403, "other users cannot delete someone's photo");
ok((await call('DELETE', `/attachments/${spare.data.id}`, null, tailor)).status === 204, 'uploader can delete an unattached photo');
ok((await call('GET', `/attachments/${spare.data.id}/url`, null, tailor)).status === 404, 'deleted photo is gone');
console.log(`\nAll ${passed} checks passed.`);
