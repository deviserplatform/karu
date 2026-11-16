# Spec Delta

## MODIFIED Requirements

### Requirement: List page endpoint
`GET /api/list/{feature}/{Page}` SHALL run the grid query of that list page and answer like the query endpoint:
`{ items, total, page, size }`, the same paging, sort and value formats; a report page on a sql query answers
`{ items, truncated }` as sql-queries says. An unknown page, or a page without a grid query, MUST return 404 naming
`<feature>/<Page>`.

#### Scenario: Product list rows
- **GIVEN** the pilot model and products `Beta` and `Alpha`
- **WHEN** a client sends `GET /api/list/catalogue/ProductList`
- **THEN** the items are `Alpha` then `Beta`, each with `id` and the keys sku, name, brand.name, category.name, price and status

#### Scenario: Computed list page
- **WHEN** a client sends `GET /api/list/catalogue/BrandList`
- **THEN** the response is 404 naming `catalogue/BrandList`

#### Scenario: Report rows
- **GIVEN** the sample and brands `Lumina` and `Sonora`, each with a live product priced 300.00
- **WHEN** manager.dev sends `GET /api/list/catalogue/BrandSummaryReport?p.minPrice=100`
- **THEN** the items are Lumina then Sonora, each with exactly the keys brand, products and averagePrice and no `id` or `_actions`, and `truncated` is false
