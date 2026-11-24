# Design: add-stacked-sections

## D1. A semantic layout, not sizes

The key is `layout` with the values `grid` and `stacked`. Field widths and column counts stay out of the model: `stacked` means "read top to bottom as a short list", and the renderer chooses the width. This keeps the UI model semantic, as ADR-0024 requires, and keeps column counts and pixel values out of YAML.

## D2. Metadata

`UiSection` gains `Layout`, always `"grid"` or `"stacked"`. The value is never omitted, so clients need no default. The untitled section of the remaining fields is `grid`. `CreateSections` copies the layout.

## D3. Rendering

A stacked section's field container is `grid grid-cols-1 max-w-sm` instead of `grid grid-cols-1 md:grid-cols-2`. Inputs fill the container, so they become narrower. Value fields inside a stacked section use one column for their parts as well. On phones every section is one column already, so nothing changes there.

## D4. Validation

`layout` is checked like the other enumerated keys (template, intent): an unknown value is a schema error at the value that lists `grid` and `stacked`. Nothing else depends on it.
