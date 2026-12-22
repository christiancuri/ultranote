using UltraNote.Agents.Tests.Support;

// Started by the tests as a child process, standing in for a CLI. The test runner itself never comes through here.
return await FakeCliProgram.RunAsync(args);
