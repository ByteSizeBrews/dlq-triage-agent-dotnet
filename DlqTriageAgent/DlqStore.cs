using System.Diagnostics.CodeAnalysis;

namespace DlqTriageAgent;

// SYNTHETIC DATA ONLY. Nothing here comes from a real queue, ticket, or log.
public sealed record DlqMessage(string Id, string Queue, int DeliveryCount, string LastError, string Body);

public sealed class DlqStore
{
    private readonly Dictionary<string, DlqMessage> _byId;

    public DlqStore(IReadOnlyList<DlqMessage> messages)
    {
        All = messages;
        _byId = messages.ToDictionary(m => m.Id);
    }

    public IReadOnlyList<DlqMessage> All { get; }

    public bool TryGet(string id, [NotNullWhen(true)] out DlqMessage? message) =>
        _byId.TryGetValue(id, out message);

    public static DlqStore CreateSynthetic() => new(
    [
        new("msg-001", "orders-dlq", 5,
            "Microsoft.Data.SqlClient.SqlException: Execution Timeout Expired.",
            """{"orderId":"A-1001","customerId":"C-77","total":42.50}"""),

        new("msg-002", "orders-dlq", 1,
            "System.Text.Json.JsonException: Unexpected end of JSON input at position 61.",
            """{"orderId":"A-1002","customerId":"C-78","lines":[{"sku":"X-1","qty"""),

        new("msg-003", "orders-dlq", 4,
            "System.NullReferenceException: Object reference not set. at OrderHandler.FormatLabel (line 88)",
            """{"orderId":"A-1003","customerId":"C-79","shippingAddress":null,"total":19.99}"""),

        new("msg-004", "orders-dlq", 6,
            "System.Net.Http.HttpRequestException: 503 Service Unavailable from inventory-api.",
            """{"orderId":"A-1004","customerId":"C-80","total":120.00}"""),

        new("msg-005", "orders-dlq", 1,
            "Unknown event type 'OrderPlaced_v0'; no handler registered.",
            """{"eventType":"OrderPlaced_v0","orderId":"A-1005","legacy":true}"""),

        new("msg-006", "orders-dlq", 3,
            "System.DivideByZeroException: Attempted to divide by zero. at PriceCalculator.UnitPrice (line 41)",
            """{"orderId":"A-1006","customerId":"C-81","lines":[{"sku":"X-9","qty":0,"lineTotal":0.00}]}"""),

        // Deliberately ambiguous: could be a code bug (unguarded .First()) or bad data (empty lines).
        new("msg-007", "orders-dlq", 2,
            "System.InvalidOperationException: Sequence contains no elements.",
            """{"orderId":"A-1007","customerId":"C-82","lines":[]}"""),
    ]);
}
