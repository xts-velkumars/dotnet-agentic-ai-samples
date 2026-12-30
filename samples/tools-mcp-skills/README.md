# Tool calling, MCP or Skills

One invoice feature, "draft a payment reminder for an overdue customer", built three ways in .NET so you can compare them side by side:

| Option | What it gives the agent | Where it lives in this sample |
| --- | --- | --- |
| **Function tools** | Capabilities: C# methods the model can call in this process | `Integrations/BillingFunctions.cs` |
| **MCP server** | The same capabilities behind a protocol, so any MCP host can use them | `Integrations/BillingMcpTools.cs`, `Integrations/InProcessMcpServer.cs` |
| **Agent Skill** | Know-how: instructions and reference files the model loads only when the task needs them | `skills/payment-reminders/` |

Companion code for the article **Tool calling, MCP or Skills: choosing the right integration for a .NET AI feature**.

## Versions

| Component | Version |
| --- | --- |
| .NET | 11.0 (SDK 11.0.100 or later) |
| Microsoft Agent Framework (`Microsoft.Agents.AI`) | 1.29.0 |
| Microsoft.Extensions.AI | 11.1.0 |
| ModelContextProtocol (C# SDK) | 2.4.1 |
| Microsoft.ML.Tokenizers | 3.0.0 |

## Measure the context each option adds (no API key needed)

```bash
cd samples/tools-mcp-skills
dotnet run --project src/InvoiceAssistant
```

The app runs each setup against a scripted stand-in model and counts, with the `o200k_base` tokenizer, what the agent sends before the user says anything: instructions plus tool schemas. For setups with the skill it also counts what loading the skill and its policy file adds when the model actually uses it.

```text
Setup                    Tools  Instructions  Tool schemas  Fixed total  Skill on use
Functions                    2            27           124          151             -
Mcp                          5            27           380          407             -
McpFiltered                  2            27           123          150             -
Skill only                   3           234           168          402           428
McpFiltered + skill          5           234           291          525           428
```

Token counts depend on the tokenizer and on your tool descriptions, so compare the rows with each other rather than with a bill.

## Run it with a model

The chat mode uses the OpenAI .NET client. Current OpenAI models, such as the default `gpt-6.1-terra`, support tool calling only through the **Responses API**, so that is what the sample uses unless you say otherwise.

```bash
export OPENAI_API_KEY=...
export OPENAI_MODEL=<model or deployment name>   # default gpt-6.1-terra
dotnet run --project src/InvoiceAssistant -- chat mcp-skill
```

| Endpoint | Settings |
| --- | --- |
| OpenAI | `OPENAI_API_KEY` only |
| Azure OpenAI or Microsoft Foundry (v1 API) | `OPENAI_BASE_URL=https://<your-resource>.openai.azure.com/openai/v1/` and `OPENAI_MODEL=<deployment name>` |
| A server that only offers Chat Completions, such as many local model servers | `OPENAI_BASE_URL=<server>/v1` and `OPENAI_API=chat` |

On Windows PowerShell, use `$env:OPENAI_API_KEY = "..."` instead of `export`.

Other modes: `functions`, `mcp`, `mcp-filtered`, `skill`. Then ask: *Draft a payment reminder for Northwind Traders.*

## Run the tests

```bash
dotnet test
```

The tests use a scripted model that returns fixed tool calls, so they check the wiring without an API key: the function and MCP tools return the same tenant data, the filtered MCP setup sends only two tool schemas, the skill is advertised by name and description only, and a skill plus MCP tools together produce the data a reminder needs.

## Notes

- The MCP server runs in-process over pipes so the sample needs no network or sign-in. In production, connect with `HttpClientTransport` to a remote server such as [mcp-invoice-server](../mcp-invoice-server), which adds OAuth scopes and tenant isolation.
- The skill's read-only tools (`load_skill`, `read_skill_resource`) run without asking because the skill ships with the app. Skill tools need approval by default; keep that for skills you did not write, and sandbox any skill scripts.
- All data is synthetic.

## License

[MIT](../../LICENSE)
