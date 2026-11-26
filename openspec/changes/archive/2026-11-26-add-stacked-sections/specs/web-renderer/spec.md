# Spec Delta: web-renderer

## ADDED Requirements

### Requirement: Stacked sections
The form and detail templates SHALL render a section with `layout: stacked` as one field per line, in section order, in a column narrower than a grid section. A grid section keeps two columns from the medium breakpoint up.

#### Scenario: Order amounts
- **GIVEN** an order detail page whose `Amounts` section is stacked with subtotal, total excl VAT, total VAT and total
- **WHEN** the page is opened on a desktop viewport
- **THEN** the four fields appear one below the other in that order, and each input is narrower than an input of a grid section
