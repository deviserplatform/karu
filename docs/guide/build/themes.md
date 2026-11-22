# Themes

A theme gives the web UI your brand colours, font and corner radius without rebuilding anything. It is one small CSS
file that sets the renderer's design tokens (CSS custom properties such as `--color-primary-600`) for light and dark
mode. It is deliberately not general CSS: you change token values, not layouts or selectors. This page shows how to
select a theme, which tokens exist, what a theme file may contain and how errors are reported.

## Select a theme

Add `theme` to `app.yaml` and create the file `themes/<name>/theme.css`:

```yaml
schemaVersion: 1
name: backoffice
label: Back office
features: [catalogue, customers]
theme: backoffice        # uses themes/backoffice/theme.css
```

- The name uses lowercase letters, digits and `-`, starting with a letter.
- The file is always `themes/<name>/theme.css` in the model folder. Other folders under `themes/` are ignored, so you
  can keep several themes and switch between them.
- Without `theme`, the renderer's own defaults apply and no file is needed.
- `karu validate` and the runtime check the selected file the same way. An invalid theme is a model error: the
  runtime does not start until it is fixed.

## Write a theme

This is the sample's theme, a teal brand for both modes:

```css
/* Backoffice branding: unlayered variables override renderer defaults in both modes. */
:root {
  --color-primary-50: #f0fdfa;
  --color-primary-100: #ccfbf1;
  --color-primary-500: #0d9488;
  --color-primary-600: #0f766e;
  --color-primary-700: #115e59;
  --color-primary-hover: #115e59;
  --color-on-primary: #ffffff;
}
[data-theme="dark"] {
  --color-primary-50: #0f2e2b;
  --color-primary-100: #134e4a;
  --color-primary-500: #2dd4bf;
  --color-primary-600: #0f766e;
  --color-primary-700: #99f6e4;
  --color-primary-hover: #115e59;
  --color-on-primary: #ffffff;
}
```

`:root` holds the light values, and `[data-theme="dark"]` the dark values. Users switch between Light, Dark and System
in the web UI. Set every token you change in both blocks: a token you set only in `:root` keeps that value in dark
mode too. Tokens you do not set keep the renderer's defaults.

Values may use colours and functions, font lists and sizes:

```css
:root {
  --color-primary-700: oklch(0.45 0.14 255);
  --color-primary-hover: color-mix(in oklab, #0b5cad 85%, black);
  --font-sans: "Inter", 'Segoe UI', system-ui, sans-serif;
  --radius-card: 0.75rem;
}
```

Keep text readable: each foreground colour should contrast well with the background it sits on, in both modes.

## Tokens

| Token | Used for |
| --- | --- |
| `--color-primary-50`, `--color-primary-100` | light brand tints: badges, the current navigation item |
| `--color-primary-500`, `--color-primary-600` | the brand colour; `600` fills primary buttons |
| `--color-primary-700` | brand-coloured text on light tints; keep it readable in both modes |
| `--color-primary-hover` | hover background of a primary button |
| `--color-on-primary` | text on a primary button |
| `--color-surface` | cards, dialogs and panels |
| `--color-canvas` | the page background |
| `--color-ink` | normal text |
| `--color-muted` | secondary text |
| `--color-line` | borders and dividers |
| `--color-link` | links |
| `--color-hover` | hover background of rows and items |
| `--color-focus` | the keyboard focus ring |
| `--color-sidebar` | the navigation panel |
| `--color-activity`, `--color-on-activity` | the activity bar on the left and its icons |
| `--color-dialog-backdrop` | the shade behind dialogs |
| `--color-danger`, `--color-danger-soft`, `--color-on-danger` | delete and other danger actions, error messages |
| `--color-success`, `--color-success-soft`, `--color-on-success` | success messages and states |
| `--color-warning`, `--color-warning-soft`, `--color-on-warning` | warnings |
| `--font-sans` | the font of the whole UI |
| `--radius-card` | the corner radius of cards, menus, messages and dialogs |

A font in `--font-sans` must already be available to the browser, for example installed on the users' machines or a
system font. A theme cannot load font files or images.

## What a theme file may contain

The file is checked line by line. Each line holds one of these:

| Line | Rule |
| --- | --- |
| blank | spaces or tabs only |
| comment | `/* ... */` on its own lines; it may span lines, but no code may share a line with it |
| block start | exactly `:root {` or `[data-theme="dark"] {` (double quotes) |
| declaration | one `--name: value;` inside a block, complete on one line |
| block end | `}` alone |

Values may contain letters, digits, spaces, `_ - . , # % + /`, parentheses and matched quotes, and only these
functions: `rgb`, `rgba`, `hsl`, `hsla`, `oklab`, `oklch`, `lab`, `lch`, `color`, `color-mix`, `var`, `calc`, `min`,
`max`, `clamp`. Because `*` is not allowed, `calc()` supports `+`, `-` and `/` but not multiplication.

Everything else is refused, including:

- ordinary properties such as `color: red` or `color-scheme`;
- other selectors (`body {`, `.button {`) and selector lists;
- `@import`, `@media` and other at-rules;
- `url(...)`, `!important`, backslashes and non-ASCII characters.

An empty file is valid and changes nothing. If a token appears several times, the last value wins, as in CSS. The
file may be at most 256 KiB, must be UTF-8, and neither it nor its folders may be symbolic links.

## Errors

A broken line is reported with its position, and the whole file is refused:

```
themes/acme/theme.css:2:3: error KARU608: theme CSS: property must be a custom property; only custom-property declarations inside :root and [data-theme="dark"] blocks are allowed
themes/acme/theme.css:3:16: error KARU608: theme CSS: value is not allowed; only custom-property declarations inside :root and [data-theme="dark"] blocks are allowed
```

Those two lines come from this file:

```css
:root {
  color: red;
  --font-sans: url(x.woff);
}
```

| Code | Meaning |
| --- | --- |
| KARU608 | A line of the theme file breaks the rules above. The reason names the problem: `selector is not allowed`, `property must be a custom property`, `expected one declaration ending in ';'`, `value is not allowed`, `block is not closed`, `comment is not closed` or `unexpected closing brace`. |
| KARU607 | The selected file cannot be read: it is missing, too large, not UTF-8, a link, or not a regular file. Reported at `theme` in `app.yaml`, for example `app.yaml:6:8: error KARU607: theme 'acme': cannot read themes/acme/theme.css (missing)`. |

## Change a theme

- **Edit the CSS of the selected theme**: no restart is needed. The runtime reads and checks the file on every
  request, so reload the browser to see the change.
- **Change or remove `theme` in `app.yaml`**: this is a model change and needs a restart.

If the selected file becomes invalid while the runtime runs, the runtime logs the KARU608 or KARU607 diagnostics and
the web UI falls back to the default look until the file is fixed. Run `karu validate` before you commit a theme
change.

Designers usually own `themes/` (see [The app repository](app-repository.md#who-owns-what)).
