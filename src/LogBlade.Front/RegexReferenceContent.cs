internal static class RegexReferenceContent
{
    internal const string Text = """
.NET REGEX PATTERNS

This syntax belongs to .NET Regex. LogBlade uses it in Filters, parser Regex,
Regex Replace, Table and File name Regex patterns.

Characters and classes
  .                 Any character except a newline
  \d  \D             Digit / non-digit
  \w  \W             Word character / non-word character
  \s  \S             Whitespace / non-whitespace
  [abc]             One listed character
  [^abc]            One character not listed
  [a-z]             Character range
  \p{L}              Unicode letter
  \.                 Literal dot
  \\                 Literal backslash

Anchors and alternation
  ^                 Start of the current input
  $                 End of the current input
  \b                Word boundary
  a|b               Either a or b

Groups
  (...)             Numbered capture group
  (?<name>...)      Named capture group
  (?:...)           Non-capturing group

Quantifiers
  *                 Zero or more
  +                 One or more
  ?                 Zero or one
  {n}               Exactly n
  {n,}              At least n
  {n,m}             Between n and m
  *?  +?  ??        Lazy quantifiers

Examples
  ^ERROR\s+(?<message>.*)$
  user=(?<user>[^\s,]+)
  (?<timestamp>\d{4}-\d{2}-\d{2}T\S+)
  orders-.*\.log

LOGBLADE REGEX EXECUTION

These are LogBlade rules, not Regex syntax.
  Engine                    .NET Regex with NonBacktracking and CultureInvariant
  Ignore case               Controlled by the Filter option
  Filter input              One line at a time
  Filter captures           Displayed as result columns
  File name Regex           Complete file name, including extension
  File name letter case     Ignored

Lookarounds and backreferences in patterns are not supported by NonBacktracking.

LOGBLADE OUTPUT TEMPLATES

This is LogBlade syntax, not Regex pattern syntax or the full .NET replacement language.
It is used by Regex Display, Regex Replace and JSON Template output fields.

Regex Display and Regex Replace selectors
  $0                      Entire Regex match
  $1                      Numbered Regex group
  ${name}                 Named Regex group

JSON Template selectors
  ${name}                 JSON property
  ${State.Message}        Nested JSON path

LogBlade template operations
  ${upper:name}           Uppercase value
  ${lower:name}           Lowercase value
  $$                      Literal dollar sign
  \n  \r  \t  \\  \uFFFF   Output escapes

Regex Display renders the first match. Regex Replace renders the template for every match.
JSON Template resolves selectors from the parsed JSON value.

Complete parser example
  Input             12:34:56 error Disk full
  Regex pattern     ^(?<time>\S+)\s+(?<level>\w+)\s+(?<message>.*)$
  Display template  ${time} [${upper:level}] ${message}
  Result            12:34:56 [ERROR] Disk full
""";
}
