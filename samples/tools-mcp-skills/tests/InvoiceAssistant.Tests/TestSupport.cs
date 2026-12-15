using InvoiceAssistant.Billing;
using Microsoft.Extensions.AI;

namespace InvoiceAssistant.Tests;

internal sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

internal static class TestData
{
    public static readonly DateOnly Today = new(2026, 12, 15);

    public static BillingLedger Ledger() =>
        BillingLedger.CreateDemo(new FixedClock(new DateTimeOffset(2026, 12, 15, 9, 0, 0, TimeSpan.Zero)));

    /// <summary>Every tool result the agent sent back to the model, by tool call.</summary>
    public static List<string> ToolResults(IEnumerable<ChatMessage> messages) =>
        messages.SelectMany(m => m.Contents.OfType<FunctionResultContent>())
            .Select(r => r.Result?.ToString() ?? "")
            .ToList();
}
