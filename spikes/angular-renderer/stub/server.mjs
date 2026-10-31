// Tiny stub backend for the spike (node:http only, no dependencies).
// Serves: /api/* (metadata, queries, records, commands, lookups, i18n, themes list),
//         /themes/*.css from ../themes (outside the Angular build: edit without rebuild),
//         the built app from ../dist/karu-renderer/browser with SPA fallback.
import http from 'node:http';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { appModel, effectiveUi, allowedActions } from './model.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));
const root = path.resolve(here, '..');
const distDir = path.join(root, 'dist', 'karu-renderer', 'browser');
const themesDir = path.join(root, 'themes');
const port = Number(process.env.PORT ?? 4300);

// ---------- decimals: strings on the wire, BigInt minor units for arithmetic ----------
const toMinor = (s, scale = 2) => {
  const neg = s.startsWith('-');
  const [i, f = ''] = s.replace('-', '').split('.');
  const v = BigInt(i + f.padEnd(scale, '0').slice(0, scale));
  return neg ? -v : v;
};
const fromMinor = (v, scale = 2) => {
  const neg = v < 0n;
  const s = (neg ? -v : v).toString().padStart(scale + 1, '0');
  return (neg ? '-' : '') + s.slice(0, -scale) + '.' + s.slice(-scale);
};
const cmpDec = (a, b) => {
  const x = toMinor(a), y = toMinor(b);
  return x < y ? -1 : x > y ? 1 : 0;
};

// ---------- data ----------
function seed() {
  const customers = [
    ['Aurora Audio', 'Oslo', true], ['Bright Bits', 'Berlin', false], ['Circuit City Outlet', 'Lyon', false],
    ['Delta Devices', 'Madrid', true], ['Echo Electronics', 'Milan', false], ['Fusion Phones', 'Vienna', false],
    ['Gadget Garage', 'Zurich', false], ['Helix Hi-Fi', 'Prague', true],
  ].map(([name, city, vip], i) => ({ id: i + 1, name, city, vip }));
  const products = [
    ['Noise-cancelling headphones', '249.99'], ['USB-C charger 65W', '39.90'], ['4K monitor 27"', '329.00'],
    ['Mechanical keyboard', '119.50'], ['Wireless mouse', '24.95'], ['Smart speaker', '89.00'],
  ].map(([name, price], i) => ({ id: i + 1, name, price }));
  const statuses = ['Submitted', 'Submitted', 'Draft', 'Submitted', 'Approved', 'Draft', 'Submitted', 'Rejected'];
  const orders = [];
  for (let i = 0; i < 30; i++) {
    const nLines = i % 5 === 2 ? 0 : 1 + (i % 3); // some drafts have no lines -> HasAtLeastOneLine fails
    const lines = [];
    for (let l = 0; l < nLines; l++) {
      const p = products[(i + l) % products.length];
      lines.push({ id: i * 10 + l, productId: p.id, quantity: 1 + ((i + l) % 4), unitPrice: p.price });
    }
    orders.push({
      id: i + 1,
      number: `SO-${1001 + i}`,
      customerId: customers[(i * 3) % customers.length].id,
      status: statuses[i % statuses.length],
      orderDate: `2026-10-${String(1 + (i % 27)).padStart(2, '0')}`,
      priority: 1 + (i % 5),
      discount: ['0.00', '5.00', '2.50', '10.00'][i % 4],
      rush: i % 4 === 0,
      note: i % 3 === 0 ? `Call before delivery (${i})` : '',
      lines,
    });
  }
  // Precision probe: a total beyond Number.MAX_SAFE_INTEGER (2^53) with cents.
  orders[3].lines = [{ id: 999, productId: 3, quantity: 1, unitPrice: '12345678901234567.89' }];
  return { customers, products, orders };
}
let db = seed();

const lineTotal = (l) => fromMinor(toMinor(l.unitPrice) * BigInt(l.quantity));
const orderTotal = (o) => fromMinor(o.lines.reduce((s, l) => s + toMinor(l.unitPrice) * BigInt(l.quantity), 0n));
const customerRef = (id) => {
  const c = db.customers.find((x) => x.id === id);
  return c ? { id: c.id, display: c.name } : null;
};

function orderRow(o, role) {
  return {
    id: o.id, number: o.number, customer: customerRef(o.customerId), status: o.status, orderDate: o.orderDate,
    priority: o.priority, discount: o.discount, rush: o.rush, total: orderTotal(o), note: o.note,
    _actions: allowedActions(role, 'Order', o),
  };
}
function orderRecord(o, role) {
  return {
    ...orderRow(o, role),
    lines: o.lines.map((l) => {
      const p = db.products.find((x) => x.id === l.productId);
      return { id: l.id, product: { id: p.id, display: p.name }, quantity: l.quantity, unitPrice: l.unitPrice, lineTotal: lineTotal(l) };
    }),
  };
}
const customerRow = (c) => ({ ...c, _actions: [] });

// ---------- query engine (stub) ----------
const typeOf = (entity, field) => {
  const d = appModel.entities[entity].fields[field];
  return d?.ref ? 'ref' : d?.type;
};
const scalar = (row, field) => {
  const v = row[field];
  return v && typeof v === 'object' ? v.display : v;
};
function compare(type, a, b) {
  if (a === null || a === undefined || a === '') return b === null || b === undefined || b === '' ? 0 : -1;
  if (b === null || b === undefined || b === '') return 1;
  if (type === 'decimal') return cmpDec(String(a), String(b));
  if (type === 'int') return Number(a) - Number(b);
  if (type === 'bool') return (a ? 1 : 0) - (b ? 1 : 0);
  return String(a).localeCompare(String(b));
}
function test(type, op, actual, value) {
  if (op === 'isNull') return actual === null || actual === undefined || actual === '';
  if (type === 'bool') value = value === 'true';
  const s = String(actual ?? '').toLowerCase(), v = String(value).toLowerCase();
  switch (op) {
    case 'eq': return type === 'string' || type === 'ref' || type === 'enum' ? s === v : compare(type, actual, value) === 0;
    case 'ne': return type === 'string' || type === 'ref' || type === 'enum' ? s !== v : compare(type, actual, value) !== 0;
    case 'lt': return compare(type, actual, value) < 0;
    case 'le': return compare(type, actual, value) <= 0;
    case 'gt': return compare(type, actual, value) > 0;
    case 'ge': return compare(type, actual, value) >= 0;
    case 'in': return String(value).split(',').map((x) => x.toLowerCase()).includes(s);
    case 'contains': return s.includes(v);
    case 'startsWith': return s.startsWith(v);
    default: throw new Error(`unknown operator ${op}`);
  }
}

function runQuery(name, params, role) {
  const q = appModel.queries[name];
  if (!q) return [404, { errors: [{ field: null, message: `Unknown query ${name}` }] }];
  const ui = effectiveUi();
  const page = Object.values(ui.pages).find((p) => p.query === name && p.template === 'list');
  const allowedFilters = new Set((page?.userFilters ?? []).map((f) => f.field));
  const allowedSort = new Set((page?.columns ?? []).map((c) => c.field));
  let rows = q.from === 'Order' ? db.orders.map((o) => orderRow(o, role)) : db.customers.map(customerRow);
  for (const [f, vals] of Object.entries(q.where ?? {})) rows = rows.filter((r) => vals.includes(r[f]));
  const errors = [];
  for (const raw of params.getAll('f')) {
    const [field, op, ...rest] = raw.split(':');
    const value = rest.join(':');
    if (!allowedFilters.has(field)) { errors.push({ field, message: `Filtering on ${field} is not allowed` }); continue; }
    const t = typeOf(q.from, field);
    rows = rows.filter((r) => test(t, op, scalar(r, field), value));
  }
  if (errors.length) return [400, { errors }];
  const sort = params.get('sort') ?? q.orderBy?.[0];
  if (sort && !allowedSort.has(sort)) return [400, { errors: [{ field: sort, message: `Sorting on ${sort} is not allowed` }] }];
  const dir = params.get('dir') === 'desc' ? -1 : 1;
  if (sort) {
    const t = typeOf(q.from, sort);
    rows.sort((a, b) => dir * compare(t, scalar(a, sort), scalar(b, sort)));
  }
  const size = Math.max(1, Math.min(100, Number(params.get('size') ?? 10)));
  const pageNo = Math.max(1, Number(params.get('page') ?? 1));
  return [200, { total: rows.length, page: pageNo, size, rows: rows.slice((pageNo - 1) * size, pageNo * size) }];
}

// Server-side validation for PUT /api/entities/Order/:id. Shape: errors[{field, message}]
function validateOrder(o, body) {
  const errors = [];
  const num = String(body.number ?? '').trim();
  if (!num) errors.push({ field: 'number', message: 'Number is required.' });
  else if (num.length > 20) errors.push({ field: 'number', message: 'Number is at most 20 characters.' });
  else if (db.orders.some((x) => x.id !== o.id && x.number.toLowerCase() === num.toLowerCase()))
    errors.push({ field: 'number', message: `Order number ${num} is already used by another order.` });
  if (!body.customer?.id || !db.customers.some((c) => c.id === body.customer.id))
    errors.push({ field: 'customer', message: 'Customer is required.' });
  if (body.priority !== null && body.priority !== undefined && body.priority !== '' && (body.priority < 1 || body.priority > 5))
    errors.push({ field: 'priority', message: 'Priority must be between 1 and 5.' });
  if (body.discount && (cmpDec(body.discount, '0') < 0 || cmpDec(body.discount, '50') > 0))
    errors.push({ field: 'discount', message: 'Discount must be between 0 and 50.' });
  return errors;
}

// ---------- i18n (partial on purpose: missing keys fall back to the text in metadata) ----------
const i18n = {
  en: {},
  de: {
    'app.title': 'Karu Backoffice',
    'orders.nav.OrderList': 'Aufträge',
    'orders.pages.OrderList': 'Offene Aufträge',
    'orders.pages.DraftOrders': 'Entwürfe',
    'orders.Order.number': 'Nummer',
    'orders.Order.customer': 'Kunde',
    'orders.Order.total': 'Summe',
    'orders.Order.status.Submitted': 'Eingereicht',
    'orders.Order.status.Draft': 'Entwurf',
    'orders.commands.SubmitOrder': 'Auftrag einreichen',
  },
};

// ---------- http ----------
const mime = { '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.json': 'application/json', '.ico': 'image/x-icon', '.svg': 'image/svg+xml' };
const send = (res, status, body) => {
  res.writeHead(status, { 'content-type': 'application/json', 'cache-control': 'no-store' });
  res.end(JSON.stringify(body));
};
const readBody = (req) =>
  new Promise((ok) => {
    let s = '';
    req.on('data', (c) => (s += c));
    req.on('end', () => ok(s ? JSON.parse(s) : {}));
  });
function serveFile(res, file, fallback) {
  fs.readFile(file, (err, data) => {
    if (err) {
      if (fallback) return serveFile(res, fallback);
      res.writeHead(404); return res.end('not found');
    }
    res.writeHead(200, { 'content-type': mime[path.extname(file)] ?? 'application/octet-stream', 'cache-control': 'no-store' });
    res.end(data);
  });
}

const server = http.createServer(async (req, res) => {
  const url = new URL(req.url, `http://localhost:${port}`);
  const p = url.pathname;
  const role = req.headers['x-role'] ?? 'Sales';
  try {
    if (p === '/api/metadata') return send(res, 200, effectiveUi());
    if (p === '/api/_reset' && req.method === 'POST') { db = seed(); return send(res, 200, { ok: true }); }
    if (p === '/api/themes')
      return send(res, 200, ['default', ...fs.readdirSync(themesDir).filter((f) => f.endsWith('.css')).map((f) => f.slice(0, -4))]);
    let m;
    if ((m = p.match(/^\/api\/i18n\/(\w+)$/))) return send(res, 200, i18n[m[1]] ?? {});
    if ((m = p.match(/^\/api\/queries\/(\w+)$/))) return send(res, ...runQuery(m[1], url.searchParams, role));
    if ((m = p.match(/^\/api\/lookups\/(\w+)$/))) {
      const q = (url.searchParams.get('q') ?? '').toLowerCase();
      const src = m[1] === 'Customer' ? db.customers : m[1] === 'Product' ? db.products : [];
      return send(res, 200, src.filter((x) => x.name.toLowerCase().includes(q)).slice(0, 10).map((x) => ({ id: x.id, display: x.name })));
    }
    if ((m = p.match(/^\/api\/entities\/Order\/(\d+)$/))) {
      const o = db.orders.find((x) => x.id === Number(m[1]));
      if (!o) return send(res, 404, { errors: [{ field: null, message: 'Order not found' }] });
      if (req.method === 'GET') return send(res, 200, orderRecord(o, role));
      if (req.method === 'PUT') {
        const body = await readBody(req);
        const errors = validateOrder(o, body);
        if (errors.length) return send(res, 422, { errors });
        Object.assign(o, {
          number: body.number.trim(), customerId: body.customer.id, orderDate: body.orderDate,
          priority: body.priority === '' || body.priority === null ? null : Number(body.priority),
          discount: body.discount || '0.00', rush: !!body.rush, note: body.note ?? '',
        });
        return send(res, 200, orderRecord(o, role));
      }
    }
    if ((m = p.match(/^\/api\/entities\/Customer\/(\d+)$/))) {
      const c = db.customers.find((x) => x.id === Number(m[1]));
      return c ? send(res, 200, customerRow(c)) : send(res, 404, { errors: [{ field: null, message: 'Customer not found' }] });
    }
    if ((m = p.match(/^\/api\/commands\/(\w+)$/)) && req.method === 'POST') {
      const body = await readBody(req);
      const o = db.orders.find((x) => x.id === body.id);
      if (!o) return send(res, 404, { errors: [{ field: null, message: 'Order not found' }] });
      if (!allowedActions(role, 'Order', o).includes(m[1]))
        return send(res, 403, { errors: [{ field: null, message: `${m[1]} is not allowed for ${role} in state ${o.status}` }] });
      if (o.lines.length === 0) // HasAtLeastOneLine (C# rule in the real runtime)
        return send(res, 422, { errors: [{ field: 'lines', message: 'An order needs at least one line before it can be submitted.' }] });
      o.status = 'Submitted';
      return send(res, 200, orderRecord(o, role));
    }
    if (p.startsWith('/api/')) return send(res, 404, { errors: [{ field: null, message: 'No such endpoint' }] });
    if (p.startsWith('/themes/')) return serveFile(res, path.join(themesDir, path.basename(p)));
    const file = path.join(distDir, path.normalize(p).replace(/^(\.\.[/\\])+/, ''));
    return serveFile(res, p === '/' ? path.join(distDir, 'index.html') : file, path.join(distDir, 'index.html'));
  } catch (e) {
    console.error(e);
    send(res, 500, { errors: [{ field: null, message: String(e) }] });
  }
});
server.listen(port, () => console.log(`stub listening on http://localhost:${port}`));
