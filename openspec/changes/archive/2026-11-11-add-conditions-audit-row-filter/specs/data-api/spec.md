# Spec Delta

## MODIFIED Requirements

### Requirement: Update one record
`PUT /api/data/{feature}/{Entity}/{id}` with a JSON object SHALL replace every declared field of that live record
except its state fields and computed fields, with the create rules: a field left out becomes null, and `required` still
applies; a field that is read-only now (field `readonlyWhen`) keeps its stored value when left out. It SHALL return 200 with the stored record. An id with no live record MUST return 404, and nothing is written.

#### Scenario: Change a price
- **GIVEN** Draft product 7 with price `"1299.00"`
- **WHEN** a client sends `PUT /api/data/catalogue/Product/7` with all its fields except `status` and `price` `"1199.00"`
- **THEN** the response is 200 with `price` `"1199.00"` and `id` 7, and a following read returns the new price

#### Scenario: Required field left out
- **WHEN** a client sends a PUT for product 7 without `name`
- **THEN** the response is 422 with `{ "field": "name", "code": "required" }` and product 7 is unchanged

#### Scenario: Update a missing record
- **WHEN** a client sends `PUT /api/data/catalogue/Product/999` with valid fields and no product 999 exists
- **THEN** the response is 404 and no record is inserted
