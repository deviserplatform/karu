# UI overrides delta

## ADDED Requirements

### Requirement: Optional navigation group icon
A navigation group SHALL accept optional string `icon` from this vocabulary: boxes, package, users, contact, shopping-cart, receipt, chart-no-axes-combined, clipboard-check, calendar-days, warehouse, truck, settings, file-text, folder-open, circle-help, layout-dashboard. An omitted icon SHALL remain absent. Other names or types MUST fail schema validation at file:line. Item-level icons and CSS classes MUST remain schema errors.

#### Scenario: Group icon loads
- **GIVEN** a UI group `{ label: Catalogue, icon: package, items: [ProductList] }`
- **WHEN** the model is loaded
- **THEN** it succeeds and the group's icon is package without changing its items or order

#### Scenario: Unknown icon
- **GIVEN** a UI group whose icon value is spaceship on line 4
- **WHEN** the model is loaded
- **THEN** KARU204 points to that UI file's line 4 and lists the permitted icon values

#### Scenario: Wrong type and wrong location
- **GIVEN** a group with `icon: 7`, or a navigation item with `icon: package`
- **WHEN** the model is loaded
- **THEN** the former fails string validation and the latter fails the allowed-key check at the offending value or key

#### Scenario: No icon and no future keywords
- **GIVEN** an existing UI file without icons
- **WHEN** it is loaded
- **THEN** it remains valid, while adding class, visibleWhen, placement or parameters at an unsupported location still fails schema validation
