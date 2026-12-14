using System;
using System.IO;
using CapsulDock.Services;
using Xunit;

namespace CapsulDock.Tests;

public class ErrorJournalTests
{
    [Fact]
    public void JournalKeepsDiagnosticTypesWithoutMessagesOrData()
    {
        var path = Path.GetTempFileName();
        try
        {
            var error = new IOException("private request", new InvalidOperationException("private response"));
            error.Data["field"] = "private data";
            new ErrorJournal(path).Record("Desktop", error);
            var entry = File.ReadAllText(path);
            Assert.Contains("Desktop", entry);
            Assert.Contains("IOException", entry);
            Assert.Contains("InvalidOperationException", entry);
            Assert.DoesNotContain("private", entry);
        }
        finally { File.Delete(path); }
    }
}
