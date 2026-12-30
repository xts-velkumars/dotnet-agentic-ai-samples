using System.ClientModel;
using InvoiceAssistant;
using InvoiceAssistant.Billing;
using InvoiceAssistant.Integrations;
using InvoiceAssistant.Measurement;
using Microsoft.Extensions.AI;
using OpenAI;

var ledger = BillingLedger.CreateDemo(TimeProvider.System);
await using var mcp = await InProcessMcpServer.StartAsync(ledger);

if (args is ["chat", ..])
{
    await ChatAsync(args.Skip(1).ToArray());
    return;
}

// Default: no API key needed. Measure what each setup puts in front of the model.
AssistantSetup[] setups =
[
    new(ToolSource.Functions, UseSkill: false),
    new(ToolSource.Mcp, UseSkill: false),
    new(ToolSource.McpFiltered, UseSkill: false),
    new(ToolSource.None, UseSkill: true),
    new(ToolSource.McpFiltered, UseSkill: true),
];

Console.WriteLine("Context added before the user types anything (o200k_base tokens)\n");
Console.WriteLine($"{"Setup",-24}{"Tools",6}{"Instructions",14}{"Tool schemas",14}{"Fixed total",13}{"Skill on use",14}");
foreach (var setup in setups)
{
    var f = await ContextFootprint.MeasureAsync(setup, ledger, mcp.Client);
    Console.WriteLine(
        $"{setup,-24}{f.ToolCount,6}{f.InstructionTokens,14}{f.ToolDefinitionTokens,14}{f.FixedTokens,13}" +
        $"{(setup.UseSkill ? f.OnDemandTokens.ToString() : "-"),14}");
}

Console.WriteLine("\nRun with a model: dotnet run -- chat [functions|mcp|mcp-filtered|skill|mcp-skill]");

async Task ChatAsync(string[] chatArgs)
{
    var setup = chatArgs.FirstOrDefault() switch
    {
        "functions" => new AssistantSetup(ToolSource.Functions, false),
        "mcp" => new AssistantSetup(ToolSource.Mcp, false),
        "mcp-filtered" => new AssistantSetup(ToolSource.McpFiltered, false),
        "skill" => new AssistantSetup(ToolSource.None, true),
        _ => new AssistantSetup(ToolSource.McpFiltered, true),
    };

    // OpenAI, Azure OpenAI or Foundry (v1 API), or any OpenAI-compatible server.
    var endpoint = Environment.GetEnvironmentVariable("OPENAI_BASE_URL");
    var apiKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY")
        ?? throw new InvalidOperationException("Set OPENAI_API_KEY (and OPENAI_BASE_URL for Azure or a local model).");
    var model = Environment.GetEnvironmentVariable("OPENAI_MODEL") ?? "gpt-6.1-terra";

    var openAi = new OpenAIClient(new ApiKeyCredential(apiKey),
        endpoint is null ? new OpenAIClientOptions() : new OpenAIClientOptions { Endpoint = new Uri(endpoint) });

    // Current OpenAI models only support tool calling through the Responses API, so it is the default.
    // Set OPENAI_API=chat for servers that only offer Chat Completions.
    // The Responses client is still marked experimental (OPENAI001) in OpenAI 2.15 and Microsoft.Extensions.AI.OpenAI 11.1.
#pragma warning disable OPENAI001
    IChatClient chatClient = Environment.GetEnvironmentVariable("OPENAI_API") is "chat"
        ? openAi.GetChatClient(model).AsIChatClient()
        : openAi.GetResponsesClient().AsIChatClient(model);
#pragma warning restore OPENAI001

    var agent = await AssistantFactory.CreateAsync(chatClient, setup, ledger, mcp.Client);
    var session = await agent.CreateSessionAsync();

    Console.WriteLine($"Invoice assistant ({setup}). Try: Draft a payment reminder for Northwind Traders. Empty line to quit.");
    while (Console.ReadLine() is { Length: > 0 } input)
    {
        try
        {
            var response = await agent.RunAsync(input, session);
            Console.WriteLine($"\n{response.Text}\n");
        }
        catch (ClientResultException ex)
        {
            Console.WriteLine($"\nThe model endpoint returned an error: {ex.Message}\n");
        }
    }
}
