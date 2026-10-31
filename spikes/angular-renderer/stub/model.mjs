// Stub of the application model + UI overrides, shaped on
// spikes/yaml-validator/sample-app/features/orders/orders.{app,ui}.yaml.
// Spike additions (not in the pilot YAML) are marked "spike:" so every field type
// the brief lists (string, int, decimal, enum, date, bool, reference) has a field.

export const appModel = {
  feature: 'orders',
  entities: {
    Order: {
      aggregate: true,
      fields: {
        number: { type: 'string', required: true, unique: true, max: 20 },
        customer: { ref: 'Customer', required: true },
        status: { type: 'enum', values: ['Draft', 'Submitted', 'Approved', 'Rejected'] },
        orderDate: { type: 'date', required: true }, // spike: date
        priority: { type: 'int', min: 1, max: 5 }, // spike: int with min/max
        discount: { type: 'decimal', scale: 2, min: '0', max: '50' }, // spike: decimal with min/max
        rush: { type: 'bool' }, // spike: bool
        total: { type: 'decimal', scale: 2, computed: 'OrderTotal' },
        note: { type: 'string', max: 200 },
      },
      children: { lines: 'OrderLine' },
    },
    OrderLine: {
      fields: {
        product: { ref: 'Product', required: true },
        quantity: { type: 'int', required: true, min: 1 },
        unitPrice: { type: 'decimal', scale: 2 }, // spike
        lineTotal: { type: 'decimal', scale: 2, computed: 'LineTotal' }, // spike
      },
    },
    Customer: {
      aggregate: true,
      fields: {
        name: { type: 'string', required: true, max: 60 },
        city: { type: 'string', max: 60 },
        vip: { type: 'bool' },
      },
    },
    Product: { fields: { name: { type: 'string', required: true }, price: { type: 'decimal', scale: 2 } } },
  },
  queries: {
    OpenOrders: { from: 'Order', where: { status: ['Submitted'] }, orderBy: ['number'] },
    DraftOrders: { from: 'Order', where: { status: ['Draft'] }, orderBy: ['number'] }, // spike
    AllCustomers: { from: 'Customer', orderBy: ['name'] }, // spike: default query for the default list
  },
  commands: {
    SubmitOrder: { on: 'Order', rules: ['HasAtLeastOneLine'], transition: { from: 'Draft', to: 'Submitted' } },
  },
  stateMachines: { 'Order.status': { Draft: ['Submitted'], Submitted: ['Approved', 'Rejected'] } },
  permissions: {
    Order: { read: ['Sales', 'Manager'], create: ['Sales'] },
    SubmitOrder: ['Sales'],
  },
};

// orders.ui.yaml (overrides only, ADR-0007). Spike additions marked.
export const uiModel = {
  navigation: [{ label: 'Orders', page: 'OrderList' }],
  pages: {
    OrderList: {
      template: 'list',
      grid: {
        query: 'OpenOrders',
        columns: ['number', 'customer', 'status', 'total'],
        userFilters: ['number', 'customer', 'status'],
        actions: ['SubmitOrder'],
        // spike: Q5 failure mode. These class names exist ONLY in metadata.
        // bg-fuchsia-200 is not in any template -> not in built CSS -> unstyled.
        // bg-lime-200 is safelisted with @source inline() in styles.css -> styled.
        columnClasses: { total: 'bg-fuchsia-200 text-fuchsia-900', status: 'bg-lime-200' },
      },
    },
    // spike: a page that is almost all defaults (no columns, no filters given)
    DraftOrders: { template: 'list', grid: { query: 'DraftOrders', actions: ['SubmitOrder'] } },
    OrderDetail: {
      template: 'detail', // pilot YAML says "detail" although the page holds a form
      form: {
        entity: 'Order',
        sections: [
          { title: 'Header', fields: ['number', 'customer', 'status', 'orderDate', 'priority', 'discount', 'rush', 'total'] },
          { title: 'Review', fields: ['note'], visibleWhen: { field: 'status', op: 'ne', value: 'Draft' } },
          { title: 'Lines', grid: 'lines' },
        ],
        // spike: a UI-level pattern rule on top of the model's max: 20
        fieldRules: { number: { pattern: '^SO-\\d{4,}$', patternMessage: { key: 'orders.Order.number.pattern', text: 'Use the form SO-1234' } } },
      },
    },
    // spike: template name the renderer does not have (failure mode for Q1)
    OrderBoard: { template: 'kanban', grid: { query: 'OpenOrders' } },
  },
};

const humanise = (s) => s.replace(/([a-z])([A-Z])/g, '$1 $2').replace(/^./, (c) => c.toUpperCase());
const label = (key, text) => ({ key, text });

function fieldMeta(feature, entityName, name, def, rules = {}) {
  const f = {
    field: name,
    label: label(`${feature}.${entityName}.${name}`, humanise(name)),
    type: def.ref ? 'ref' : def.type,
    required: !!def.required,
    readOnly: !!def.computed || name === 'status', // status only changes through commands
  };
  if (def.ref) f.ref = { entity: def.ref, lookup: `/api/lookups/${def.ref}` };
  if (def.values)
    f.values = def.values.map((v) => ({ value: v, label: label(`${feature}.${entityName}.${name}.${v}`, v) }));
  if (def.scale !== undefined) f.scale = def.scale;
  // "max" in the YAML means length for strings and value for numbers; resolved here.
  if (def.type === 'string') {
    if (def.max !== undefined) f.maxLength = def.max;
    if (def.min !== undefined) f.minLength = def.min;
  } else {
    if (def.min !== undefined) f.min = def.min;
    if (def.max !== undefined) f.max = def.max;
  }
  Object.assign(f, rules);
  return f;
}

const opsFor = (type) =>
  ({
    string: ['contains', 'startsWith', 'eq', 'ne'],
    ref: ['contains', 'startsWith', 'eq'],
    enum: ['eq', 'ne'],
    int: ['eq', 'ne', 'lt', 'le', 'gt', 'ge'],
    decimal: ['eq', 'ne', 'lt', 'le', 'gt', 'ge'],
    date: ['eq', 'lt', 'le', 'gt', 'ge'],
    bool: ['eq'],
  })[type] ?? ['eq'];

// ADR-0007: effective UI = computed defaults + UI overrides. The same function would
// back the "print effective UI" CLI command.
export function effectiveUi(app = appModel, ui = uiModel) {
  const fe = app.feature;
  const pages = {};
  const routeOf = (name) =>
    name
      .replace(/([a-z])([A-Z])/g, '$1-$2')
      .toLowerCase();

  // Defaults: one list + one form per aggregate entity.
  for (const [en, e] of Object.entries(app.entities)) {
    if (!e.aggregate) continue;
    const q = Object.entries(app.queries).find(([, q]) => q.from === en)?.[0];
    pages[`${en}List`] = { template: 'list', grid: { query: q } };
    pages[`${en}Detail`] = {
      template: 'form',
      form: {
        entity: en,
        sections: [
          { title: 'General', fields: Object.keys(e.fields) },
          ...Object.keys(e.children ?? {}).map((c) => ({ title: humanise(c), grid: c })),
        ],
      },
    };
  }
  // Overrides win, page by page.
  for (const [pn, p] of Object.entries(ui.pages)) pages[pn] = p;

  const out = {};
  for (const [pn, p] of Object.entries(pages)) {
    const isDefault = !ui.pages[pn];
    const base = { name: pn, template: p.template, isDefault, title: label(`${fe}.pages.${pn}`, humanise(pn)) };
    if (p.grid) {
      const q = app.queries[p.grid.query];
      const en = q.from;
      const ent = app.entities[en];
      const cols = p.grid.columns ?? Object.keys(ent.fields);
      const classes = p.grid.columnClasses ?? {};
      const detail = `${en}Detail`;
      out[pn] = {
        ...base,
        route: routeOf(pn.replace(/List$/, 's')),
        entity: en,
        query: p.grid.query,
        columns: cols.map((c) => ({ ...fieldMeta(fe, en, c, ent.fields[c]), sortable: true, cssClass: classes[c] })),
        userFilters: (p.grid.userFilters ?? []).map((c) => {
          const m = fieldMeta(fe, en, c, ent.fields[c]);
          return { ...m, ops: opsFor(m.type) };
        }),
        actions: (p.grid.actions ?? Object.entries(app.commands).filter(([, c]) => c.on === en).map(([n]) => n)).map(
          (c) => ({ command: c, label: label(`${fe}.commands.${c}`, humanise(c)) }),
        ),
        defaultSort: { field: q.orderBy?.[0] ?? cols[0], dir: 'asc' },
        pageSize: 10,
        rowLink: pages[detail] ? detail : null,
      };
    } else if (p.form) {
      const en = p.form.entity;
      const ent = app.entities[en];
      const rules = p.form.fieldRules ?? {};
      out[pn] = {
        ...base,
        route: routeOf(pn.replace(/Detail$/, 's')) + '/:id',
        entity: en,
        sections: p.form.sections.map((s) => {
          const sec = { title: label(`${fe}.pages.${pn}.${s.title}`, s.title), visibleWhen: s.visibleWhen };
          if (s.fields) sec.fields = s.fields.map((f) => fieldMeta(fe, en, f, ent.fields[f], rules[f]));
          if (s.grid) {
            const ce = ent.children[s.grid];
            sec.grid = {
              child: s.grid,
              entity: ce,
              columns: Object.entries(app.entities[ce].fields).map(([f, d]) => fieldMeta(fe, ce, f, d)),
            };
          }
          return sec;
        }),
        actions: Object.entries(app.commands)
          .filter(([, c]) => c.on === en)
          .map(([c]) => ({ command: c, label: label(`${fe}.commands.${c}`, humanise(c)) })),
      };
    }
  }
  // Fix up rowLink to the detail page's route.
  for (const p of Object.values(out)) if (p.rowLink) p.rowLink = out[p.rowLink]?.route ?? null;

  const navPages = new Set(ui.navigation.map((n) => n.page));
  const navigation = [
    ...ui.navigation.map((n) => ({ page: n.page, label: label(`${fe}.nav.${n.page}`, n.label) })),
    // Pages that are lists but not in the explicit navigation are appended (spike choice, open question).
    ...Object.values(out)
      .filter((p) => p.template !== 'form' && p.template !== 'detail' && !navPages.has(p.name))
      .map((p) => ({ page: p.name, label: p.title })),
  ];
  return { app: { title: label('app.title', 'Karu back office') }, navigation, pages: out };
}

export function allowedActions(role, entity, record, app = appModel) {
  const res = [];
  for (const [cn, c] of Object.entries(app.commands)) {
    if (c.on !== entity) continue;
    const roles = app.permissions[cn] ?? [];
    if (!roles.includes(role)) continue;
    if (c.transition && record.status !== c.transition.from) continue;
    res.push(cn);
  }
  return res;
}
