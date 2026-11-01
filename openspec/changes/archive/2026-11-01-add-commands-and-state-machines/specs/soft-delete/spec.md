# Spec Delta

## ADDED Requirements

### Requirement: Delete keeps the row
Deleting a record SHALL set its `deletedAt` to the current UTC time and change nothing else. The row MUST stay in its
table, and from then on every compiled read treats it as deleted.

#### Scenario: Row kept after delete
- **GIVEN** product 7 with SKU `TV-55-OLED`
- **WHEN** a permitted caller deletes product 7
- **THEN** the `catalogue_product` row with id 7 still exists with SKU `TV-55-OLED` and a non-null `deleted_at` near the current UTC time, and listing products does not return it

#### Scenario: Deleted SKU free again
- **GIVEN** product 7 with SKU `TV-55-OLED`, deleted through the API
- **WHEN** a client posts a new product with SKU `TV-55-OLED`
- **THEN** the response is 201
