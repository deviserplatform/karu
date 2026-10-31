#!/usr/bin/env python3
"""Generate the broken fixture folders: each is a full copy of sample-app with exactly one deliberate mistake.

Writes tests/Karu.Validator.Tests/fixtures/<case>/ (the app) and <case>/expected.txt with lines
"<file>:<line>:<col> <CODE>" (col 0 = any column, line 0 = any line). Run from the spike folder:
    python3 tests/make_fixtures.py
"""
import os, shutil

HERE = os.path.dirname(os.path.abspath(__file__))
SPIKE = os.path.dirname(HERE)
SRC = os.path.join(SPIKE, "sample-app")
OUT = os.path.join(HERE, "Karu.Validator.Tests", "fixtures")

O = "features/orders/orders.app.yaml"
U = "features/orders/orders.ui.yaml"
C = "features/catalogue/catalogue.app.yaml"
M = "app.yaml"

# (case, file, old, new, [(code, anchor)])  anchor = text in the new file whose first position is the expected location;
# None = file:1:1; "*" = any line.
CASES = [
    # --- schema error classes ---
    ("schema-wrong-type", O, "quantity: { type: int, required: true", "quantity: { type: int, required: yes", [("KARU203", "yes")]),
    ("schema-unknown-key", O, "unique: true, max: 20", "unique: true, maxLength: 20", [("KARU201", "maxLength")]),
    ("schema-missing-required", O, "HasAtLeastOneLine: { kind: rule, input: Order }", "HasAtLeastOneLine: { input: Order }",
        [("KARU202", "HasAtLeastOneLine: {"), ("KARU304", "HasAtLeastOneLine]")]),
    ("schema-bad-operator", O, "op: ge, value: 1000", "op: gte, value: 1000", [("KARU204", "gte")]),
    ("schema-operator-case", O, "op: in, value", "op: IN, value", [("KARU204", "IN,")]),
    ("schema-null-value", O, "op: eq, value: true", "op: eq, value: null", [("KARU203", "value: null")]),
    ("schema-bad-name", O, "quantity: { type: int", "Quantity: { type: int", [("KARU205", "Quantity")]),
    ("schema-version-missing", M, "schemaVersion: 1\n", "", [("KARU603", None)]),
    ("schema-version-unsupported", M, "schemaVersion: 1", "schemaVersion: 2", [("KARU603", "2")]),
    ("yaml-syntax", U, "columns: [number, customer, status, total]", "columns: [number, customer, status, total", [("KARU101", "*")]),
    ("yaml-tab", U, "    template: list", "\ttemplate: list", [("KARU101", "\ttemplate")]),
    # --- cross-file rules ---
    ("ref-unresolved-local", O, "lines: OrderLine", "lines: OrderLines", [("KARU301", "OrderLines")]),
    ("ref-unresolved-qualified", O, "ref: Catalogue.Customer", "ref: Catalogue.Client", [("KARU301", "Catalogue.Client")]),
    ("ref-unknown-feature", O, "ref: Catalogue.Product", "ref: Catalog.Product", [("KARU302", "Catalog.Product")]),
    ("ref-unqualified-cross-feature", O, "ref: Catalogue.Customer", "ref: Customer", [("KARU301", "Customer,")]),
    ("layer-app-references-ui", O, "OpenOrders:\n    from: Order\n", "OpenOrders:\n    from: OrderList\n", [("KARU401", "OrderList")]),
    ("layer-entity-references-command", O, "ref: Catalogue.Product", "ref: SubmitOrder", [("KARU402", "SubmitOrder,")]),
    ("duplicate-key", O, "      note:     { type: string }\n", "      note:     { type: string }\n      number:   { type: string }\n",
        [("KARU501", "number:   { type: string }")]),
    ("duplicate-name-across-sections", O, "  OrderSubmitted: { entity: Order }\n", "  OrderSubmitted: { entity: Order }\n  Order: { entity: Order }\n",
        [("KARU502", "Order: { entity")]),
    ("contract-kind-mismatch", O, "rules: [HasAtLeastOneLine]", "rules: [OrderTotal]", [("KARU304", "OrderTotal]")]),
    ("contract-no-kind-null", O, "HasAtLeastOneLine: { kind: rule, input: Order }", "HasAtLeastOneLine:", [("KARU203", "HasAtLeastOneLine:\n"), ("KARU304", "HasAtLeastOneLine]")]),
    ("unknown-field-in-where", O, "where: { status: [Submitted] }", "where: { stauts: [Submitted] }", [("KARU305", "stauts")]),
    ("bad-value-in-condition", O, "where: { status: [Submitted] }", "where: { status: [Submited] }", [("KARU306", "Submited")]),
    ("ui-unknown-column", U, "status, total]", "status, totl]", [("KARU305", "totl")]),
    ("ui-action-not-command", U, "actions: [SubmitOrder]", "actions: [OpenOrders]", [("KARU303", "OpenOrders]")]),
    ("ui-unknown-template", U, "template: detail", "template: details", [("KARU308", "details")]),
    ("manifest-missing-feature", M, "features: [orders, catalogue]", "features: [orders, catalogue, billing]", [("KARU601", "billing")]),
    ("manifest-duplicate-feature", M, "features: [orders, catalogue]", "features: [orders, catalogue, orders]", [("KARU503", "orders]")]),
    ("unknown-role", O, "SubmitOrder: [Sales]", "SubmitOrder: [Sales, Admin]", [("KARU307", "Admin")]),
    ("bad-transition", O, "transition: { from: Draft, to: Submitted }", "transition: { from: Draft, to: Approved }", [("KARU306", "Approved }")]),
]


def pos(text, anchor, start):
    i = text.find(anchor, start)
    if i < 0:
        i = text.find(anchor)
    assert i >= 0, anchor
    line = text.count("\n", 0, i) + 1
    col = i - (text.rfind("\n", 0, i) + 1) + 1
    return line, col


def main():
    if os.path.isdir(OUT):
        shutil.rmtree(OUT)
    for case, rel, old, new, expected in CASES:
        dst = os.path.join(OUT, case)
        shutil.copytree(SRC, dst)
        path = os.path.join(dst, rel)
        text = open(path, encoding="utf-8").read()
        assert text.count(old) >= 1, (case, old)
        at = text.index(old)
        text = text.replace(old, new, 1)
        open(path, "w", encoding="utf-8").write(text)
        lines = []
        for code, anchor in expected:
            if anchor is None:
                lines.append(f"{rel}:1:1 {code}")
            elif anchor == "*":
                lines.append(f"{rel}:0:0 {code}")
            else:
                # anchors in other files are not used; search the edited file from the edit position
                l, c = pos(text, anchor, at if anchor in new else 0)
                lines.append(f"{rel}:{l}:{c} {code}")
        open(os.path.join(dst, "expected.txt"), "w").write("\n".join(lines) + "\n")
    print(f"{len(CASES)} fixtures written to {OUT}")


if __name__ == "__main__":
    main()
