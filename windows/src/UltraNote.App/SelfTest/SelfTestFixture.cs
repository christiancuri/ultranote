namespace UltraNote.App.SelfTest;

/// <summary>
/// The note the self-test round-trips and exports, the same text as on macOS (<c>UltraNote/SelfTest/SelfTestFixture.swift</c>)
/// so that the exports of both systems can be compared.
/// </summary>
internal static class SelfTestFixture
{
    /// <summary>Appears once, in the last line.</summary>
    public const string Sentinel = "ULTRANOTESENTINEL7F3A9C2E";

    private const string Head = """
        # UltraNote self-test

        Texto com acentos: ação é útil, coração, über, naïve.

        An identifier such as snake_case_name stays as typed, and so does a comparison: a < b & c > d.

        ## Lists

        - First item
          - Nested item
            - Deeply nested item
          - Another nested item
        - Second item

        1. Step one
        2. Step two
           1. Sub-step

        ### Tasks

        - [ ] Open task
        - [x] Done task
        """;

    private const string Tables = """
        ## Wide table

        | Col 1 | Col 2 | Col 3 | Col 4 | Col 5 | Col 6 | Col 7 | Col 8 |
        | --- | --- | --- | --- | --- | --- | --- | --- |
        | a1 | a2 | a3 | a4 | a5 | a6 | a7 | a8 |
        | b1 | b2 | b3 | b4 | b5 | b6 | b7 | b8 |
        | c1 | c2 | c3 | c4 | c5 | c6 | c7 | c8 |

        ## Two small tables

        | Name | Value |
        | --- | --- |
        | alpha | 1 |

        | Key | Note |
        | --- | --- |
        | beta | 2 |
        """;

    private const string Diagram = """
        ## Diagram

        ```mermaid
        graph TD
          A[Start] --> B{Ready?}
          B -->|yes| C[Export]
          B -->|no| D[Wait]
          D --> B
        ```
        """;

    /// <summary>A fenced block of 60 lines.</summary>
    private static readonly string CodeBlock = string.Join('\n', [
        "## Long code block", string.Empty, "```swift",
        .. Enumerable.Range(1, 60).Select(line => $"let value{line} = {line} * {line} // line {line} of 60"), "```"]);

    public static readonly string Markdown = string.Join(
        "\n\n", Head, Tables, Diagram, CodeBlock, $"The fixture ends with this sentinel sentence: {Sentinel}.")
        .ReplaceLineEndings("\n") + "\n";
}
