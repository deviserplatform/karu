# Model theme format

Status: add-backoffice-shell, group 3 (selection, safe read and line validation). Runtime serving of `/theme.css` and the
renderer link order are documented with group 4.

A theme is a small CSS file that overrides the renderer's design tokens (CSS custom properties) without a rebuild. It is **not
arbitrary CSS**: only the line format below is accepted, by a deterministic line-by-line checker (`Karu.Model.Themes.ThemeCss`)
with no CSS parser dependency. Anything else is refused with a positioned diagnostic.

## Selecting a theme

`app.yaml` takes one optional key, appended to the manifest schema (`schemas/manifest.schema.json`, schemaVersion stays 1):

```yaml
schemaVersion: 1
name: backoffice
label: Back office
features: [catalogue]
theme: backoffice        # selects themes/backoffice/theme.css
```

- The value must match `^[a-z][a-z0-9-]*$` (schema errors: KARU203 wrong type, KARU205 pattern, at the value). A malformed value
  gets only that schema error; the file system is not touched and no KARU607 follows.
- The file is exactly `themes/<name>/theme.css` under the model folder. There is no discovery: other folders under `themes/` are
  ignored, even invalid ones. Without `theme` nothing is required and nothing is checked.
- Version and schema checks come first: with an unsupported `schemaVersion` the loader reports the single version error (KARU603)
  and reads no theme.
- The selection is read by `ModelLoader` for both `karu validate` and runtime startup, so both report identical diagnostics. The
  result is `LoadedModel.Theme` (`ThemeFile`: name, relative path, text, manifest position). It is not part of the application
  metamodel, the effective UI or migration snapshots. When any theme error occurs `Theme` stays `null`: there is no partial theme.
- Changing the `theme` value in `app.yaml` is a model change and needs a normal runtime restart. Editing the CSS of the theme that is
  already selected needs no restart: the runtime reads and validates the file again on each request (see the runtime documentation
  of group 4).

## Supported grammar

One construct per line. UTF-8 text; an optional leading BOM; LF or CRLF line endings. An empty file is valid and equals "no
overrides". Columns are one-based and count UTF-16 characters (a BOM is not counted).

```css
/* Brand colours. A comment sits on its own lines. */
:root {
  --color-primary-600: #0b5cad;
  --font-sans: "Inter", 'Segoe UI', system-ui, sans-serif;
  --color-primary-700: oklch(0.45 0.12 250);
  --radius-card: calc(var(--radius-base) + 2px);
}

[data-theme="dark"] {
  --color-primary-600: #6aa9e9;
  --color-primary-700: color-mix(in oklab, #6aa9e9 80%, white);
}
```

| Construct | Rule |
| --- | --- |
| Blank line | Any number of spaces or tabs. |
| Comment | `/* ... */` starting a line, possibly over several lines. Nothing may follow `*/` on its line, no `/*` inside a comment (no nesting) and no comment after code on a line. |
| Block opener | Exactly `:root {` or `[data-theme="dark"] {`, with indentation and spaces before `{` optional, nothing after `{`. No selector lists, no single-quoted alias `[data-theme='dark']`, no other selector. |
| Block close | A line holding only `}`. |
| Declaration | Inside a block, one complete `--name: value;` per line. Name: `--[A-Za-z_][A-Za-z0-9_-]*`. No multi-line values. |
| Repeats | Several blocks of either kind and repeated names are legal; as in CSS, the last declaration wins. |

Inside a block anything else is refused: ordinary properties (including `color-scheme`, which the renderer owns; a theme overrides
variables only), at-rules (`@import`, `@media`, `@layer`, `@theme`), nested rules and selectors.

### Values

A value is non-empty, ends at the line's final `;`, and has balanced parentheses and quotes **on that line**. Allowed characters:
ASCII letters and digits, space and tab, `_ - . , # % + /`, parentheses and matched `"`/`'` quotes. These checks also apply inside
quoted strings: `\`, `@`, `<`, `>`, `{`, `}`, `;`, `:`, `!`, `*`, control characters (including a stray CR), non-ASCII characters and
an unbalanced quote are refused even inside a quoted string. The opposite quote character is a literal inside a balanced quoted string (`"O'Brien Sans"`).

Functions are limited to these names (case-insensitive): `rgb rgba hsl hsla oklab oklch lab lch color color-mix var calc min max
clamp`. An identifier directly before `(` that is not on the list is refused wherever it occurs (also in quotes), which covers
`url(`, `expression(`, `image-set(` and `env(`. Because `*` is outside the character set, `calc()` supports `+`, `-` and `/` but not
multiplication. Bare grouping parentheses are allowed only inside a function.

## Diagnostics

### KARU608: invalid line

```
themes/backoffice/theme.css:4:3: error KARU608: theme CSS: <reason>; only custom-property declarations inside :root and [data-theme="dark"] blocks are allowed
```

The file is the model-relative stylesheet path; line and column are those of the first offending character. One error per
offending line at most. Reasons and where they point:

| Reason | When | Column |
| --- | --- | --- |
| `selector is not allowed` | Outside a block anything but an exact opener (`body {`, `:root, :root {`, `:root { --a: 1; }`, `:root` without `{`, trailing code after a comment). Inside a block a nested rule or at-rule with `{`, or text after the closing `}`. | First character that deviates from `:root {` / `[data-theme="dark"] {` (past the line end if it stops early); first non-blank character for a nested rule. |
| `property must be a custom property` | Inside a block a line not starting `--`, or a malformed name (`--1a`, `--a.b`, `--a b`). | The first non-blank character, or the first bad name character. |
| `expected one declaration ending in ';'` | Missing `;`, `;` before the colon, a second declaration or trailing comment after the `;`, or a missing value/colon. | The end of the line, or the interior `;`. |
| `value is not allowed` | Empty value, an unsafe character or function (see Values), unbalanced quote or parenthesis. | First offending character; the opening quote or parenthesis when unclosed. |
| `block is not closed` | End of file inside a block. | The opening line of the block, at the selector. |
| `comment is not closed` | End of file inside a comment, or a `/*` nested in a comment. | The opening `/*` (or the nested `/*`). |
| `unexpected closing brace` | A `}` with no open block. | The brace. |

Recovery avoids cascades: an unsupported rule (`body {` ...) is reported once on its first line and its body is skipped until
its braces balance; an unclosed block or comment is reported once at its opening; lines after a bad declaration are still checked.

### KARU607: theme file cannot be read

```
app.yaml:5:8: error KARU607: theme 'backoffice': cannot read themes/backoffice/theme.css (<reason>)
```

Reported at the manifest `theme` value (also at request time: the runtime keeps this position in its log). Reasons: `missing`
(file, `themes` or the theme folder absent), `unreadable` (a folder or other non-regular file such as a FIFO, socket or device in place of the file, no permission, I/O error, more than
256 KiB = 262144 raw bytes (exactly 262144 is accepted), invalid UTF-8), `symbolic links are not allowed`, `path is outside model`. Messages never include an absolute host path
or exception text.

## Safe-path policy

`ThemeFiles.Read` is the only code that opens a theme, for startup, `karu validate` and every request:

1. The name must match the slug pattern, else `path is outside model` (nothing is read).
2. The resolved path must stay under the model root, compared with the OS's rules (ordinal ignoring case on Windows and macOS,
   ordinal elsewhere).
3. `themes`, `themes/<name>` and `theme.css` must not be symbolic links, junctions or other reparse points, even when they point
   inside the model. Links are never followed. Parents of the model root itself may be links.
4. On Unix the file must be a regular file. FIFOs, sockets and devices are `unreadable` and are detected by a path-based,
   no-follow system call **before** the file is opened (opening a FIFO would block): `statx` on Linux, `getattrlist` on macOS
   (ABI facts in `ThemeFileKind.cs`). Windows regular files use the portable attributes. Other Unix systems, or a libc without
   the entry point, fail closed as `unreadable`. Empty files and read-only regular files remain valid.
5. The file is read with a size cap (256 KiB inclusive of raw bytes, before BOM removal) and strict UTF-8, then the three
   components and the file type are checked again, so a swap that is visible after the read is refused.
6. The text then goes through the line grammar. Every call repeats all of this; nothing is cached.

**Limits.** This is a local model-file trust boundary, not a file-system sandbox. Between two system calls an attacker who can
already write inside the model folder (or replace its directories concurrently) could still win a race; the re-check narrows that
window but cannot close it with portable .NET file APIs (for example, a regular file swapped for a FIFO between the type check and
the open is not covered, and the post-read re-check cannot catch every concurrent swap). Protect the model folder with normal file permissions.

## API for consumers

```csharp
ThemeReadResult r = ThemeFiles.Read(model.Root, model.Theme!.Selection);   // per request
if (r.Succeeded) Serve(r.Theme!.Text);            // validated UTF-8 text, BOM removed
else foreach (var d in r.Diagnostics) log(d);     // KARU607 or KARU608, relative positions
```

`ThemeCss.Validate(relativePath, text)` runs the grammar alone on text and returns the KARU608 diagnostics in line order.
