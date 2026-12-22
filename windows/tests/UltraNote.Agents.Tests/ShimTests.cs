namespace UltraNote.Agents.Tests;

/// <summary>Reading npm and pnpm shims, and quoting for Windows. Both are plain text work, so they run anywhere.</summary>
public class ShimTests
{
    public const string NpmNode = """
        @ECHO off
        GOTO start
        :find_dp0
        SET dp0=%~dp0
        EXIT /b
        :start
        SETLOCAL
        CALL :find_dp0

        IF EXIST "%dp0%\node.exe" (
          SET "_prog=%dp0%\node.exe"
        ) ELSE (
          SET "_prog=node"
          SET PATHEXT=%PATHEXT:;.JS;=;%
        )

        endLocal & goto #_undefined_# 2>NUL || title %COMSPEC% & "%_prog%"  "%dp0%\TARGET" %*
        """;

    public const string NpmProgram = """
        @ECHO off
        GOTO start
        :find_dp0
        SET dp0=%~dp0
        EXIT /b
        :start
        SETLOCAL
        CALL :find_dp0
        "%dp0%\TARGET"   %*
        """;

    public const string Pnpm = """
        @SETLOCAL
        @IF NOT DEFINED NODE_PATH (
          @SET "NODE_PATH=C:\x\node_modules"
        )
        @IF EXIST "%~dp0\node.exe" (
          "%~dp0\node.exe"  "%~dp0\TARGET" %*
        ) ELSE (
          @SET PATHEXT=%PATHEXT:;.JS;=;%
          node  "%~dp0\TARGET" %*
        )
        """;

    [Theory]
    [InlineData(NpmNode, @"node_modules\@openai\codex\bin\codex.js")]
    [InlineData(NpmNode, @"node_modules\x\bin\launcher")]
    [InlineData(NpmProgram, @"node_modules\@anthropic-ai\claude-code\bin\claude.exe")]
    [InlineData(Pnpm, @"..\fake-agents\args.mjs")]
    public void Finds_the_target(string shim, string target)
    {
        var text = shim.Replace("TARGET", target, StringComparison.Ordinal);
        Assert.Equal(target, CommandShim.Target(text));
        Assert.Equal(target, CommandShim.Target(text.Replace("\n", "\r\n", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("@echo off\nclaude.exe %*")]
    [InlineData("\"C:\\absolute\\claude.exe\" %*")]
    [InlineData("\"%dp0%\\run.bat\" %*")] // never another script for cmd.exe
    [InlineData("\"%dp0%\\tool.js\" %*")] // nothing says Node runs it
    [InlineData("\"%dp0%\\claude.exe\" --flag")]
    public void Anything_else_is_not_a_shim_we_know(string text) => Assert.Null(CommandShim.Target(text));

    [Theory]
    [InlineData("", "\"\"")]
    [InlineData("two words", "\"two words\"")]
    [InlineData("say \"hi\"", "\"say \\\"hi\\\"\"")]
    [InlineData(@"trailing\", @"""trailing\\""")]
    [InlineData(@"a\b", @"""a\b""")]
    [InlineData("slash quote \\\"", "\"slash quote \\\\\\\"\"")]
    [InlineData("line 1\nline 2", "\"line 1\nline 2\"")]
    public void Quotes_an_argument(string argument, string expected) => Assert.Equal(expected, WindowsCommandLine.Build([argument]));

    [Fact]
    public void Refuses_what_windows_cannot_pass()
    {
        Assert.Throws<ChildProcessException>(() => WindowsCommandLine.Build(["a\0b"]));
        Assert.Throws<ChildProcessException>(() => WindowsCommandLine.Build([new string('x', WindowsCommandLine.MaxLength)]));
    }

    [Fact]
    public void Environment_block_is_sorted_and_ends_with_two_nuls() => Assert.Equal(
        "a=1\0B=ção\0c=\0\0", WindowsCommandLine.EnvironmentBlock(new Dictionary<string, string> { ["c"] = "", ["B"] = "ção", ["a"] = "1" }));
}
