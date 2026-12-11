# record-keys Specification

## Purpose
Defines the one canonical record key that identifies a record everywhere in Karu: its text forms for integer, uuid and
string keys, strict parsing, the JSON form of keys and how keys travel in URLs.

## Requirements

### Requirement: Canonical key text
Every record key SHALL have one canonical text. An integer part is a positive ASCII decimal without sign or leading
zeros, at most 9223372036854775807. A uuid part is lowercase and hyphenated (8-4-4-4-12). A string part is the stored
value (after `char(n)` trimming) and MUST NOT be empty. A single-part key's text is its part text, unescaped.

#### Scenario: Three single keys
- **GIVEN** an integer key 10248, a uuid key and a string key `EU/WEST,2`
- **WHEN** their canonical texts are produced
- **THEN** they are `10248`, the uuid in lowercase with hyphens, and `EU/WEST,2`

#### Scenario: Empty string key
- **WHEN** a string key is built from the empty string
- **THEN** it is refused

### Requirement: One form per key
Parsing a key text for a given key type SHALL accept only the canonical text. It MUST refuse a sign, leading zeros,
zero, a value above the 64-bit range, an uppercase or unhyphenated uuid, surrounding spaces and an empty string, so one
key never has two accepted texts.

#### Scenario: Leading zeros
- **WHEN** `007` is parsed as an integer key
- **THEN** it is refused, and `7` is accepted

#### Scenario: Uppercase uuid
- **WHEN** a uuid in uppercase is parsed as a uuid key
- **THEN** it is refused, and its lowercase form is accepted

### Requirement: Composite key text
A composite key SHALL join its parts' texts in key order with `,`, writing `%` in a part as `%25` and `,` as `%2C`.
Parsing a composite text MUST need the list of part types, split on `,`, unescape each part once and refuse a part
count that does not match, an unknown `%` escape, or a part that is not canonical.

#### Scenario: Composite with a comma
- **GIVEN** the parts `"A,B"` (string) and `1` (integer)
- **WHEN** the composite key is written
- **THEN** its text is `A%2CB,1`, and parsing `A%2CB,1` with types (string, integer) gives the same two parts

#### Scenario: Wrong part count
- **WHEN** `10248` is parsed with types (integer, integer)
- **THEN** it is refused

### Requirement: Keys in JSON
Wherever a record key appears in JSON (record `id`, reference `id`, event sources, platform API items), an integer key
SHALL be a JSON number and a uuid or string key a JSON string. A key given in JSON MUST have that type for its key, or
the input is refused as a type error.

#### Scenario: Integer id stays a number
- **GIVEN** a product with id 7
- **WHEN** it is read
- **THEN** its `id` is the JSON number 7

#### Scenario: String id
- **GIVEN** a territory with key `EU/WEST`
- **WHEN** it is read
- **THEN** its `id` is the JSON string `"EU/WEST"`

### Requirement: Keys in URLs
A route that takes a record key SHALL read that path segment as sent and unescape it once, so a key may contain `/`,
`%`, `,`, space, `+` and non-ASCII text. A segment that does not parse as a canonical key of the entity MUST answer as
an unknown record.

#### Scenario: Slash and its escape stay distinct
- **GIVEN** territories with keys `A/B` and `A%2FB`
- **WHEN** a client sends `GET /api/data/sales/Territory/A%2FB` and `GET /api/data/sales/Territory/A%252FB`
- **THEN** the first returns `A/B` and the second returns `A%2FB`

#### Scenario: Plus, space, comma and non-ASCII
- **GIVEN** territories with keys `A+B`, `A B`, `A,B` and `Zürich`
- **WHEN** a client reads each with the key escaped by `encodeURIComponent`
- **THEN** each request returns its own record

#### Scenario: Non-canonical integer in a URL
- **WHEN** a client sends `GET /api/data/catalogue/Product/007`
- **THEN** the response is 404 in the error shape
