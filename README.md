# .NET Agentic AI Samples

Practical, tested .NET samples for building AI agent integrations the way you would build any production API: secure by default, observable, and easy to run locally.

## Samples

| Sample | What it shows | Stack |
| --- | --- | --- |
| [mcp-invoice-server](samples/mcp-invoice-server) | A multi-tenant MCP server with OAuth scopes per tool, tenant isolation from the access token, and human confirmation for destructive actions using Multi Round-Trip Requests | .NET 10, ASP.NET Core, MCP C# SDK 2.4.1 |
| [tools-mcp-skills](samples/tools-mcp-skills) | One invoice feature built as function tools, an MCP server and an Agent Skill, with a token count of what each one adds to the model's context | .NET 11, Microsoft Agent Framework 1.29.0, MCP C# SDK 2.4.1 |
| [multi-tenant-efcore-postgres](samples/multi-tenant-efcore-postgres) | Tenant isolation for the data behind your APIs and agents: EF Core query filters and PostgreSQL row-level security, attacked separately and measured | .NET 11, EF Core 11.0.1, PostgreSQL 18 and 19 |

More samples (agent orchestration, RAG, approval workflows) will follow.

## Requirements

- .NET 10 SDK, and the .NET 11 SDK for tools-mcp-skills and multi-tenant-efcore-postgres
- Docker, for the PostgreSQL sample's tests and benchmark
- For the HTTP samples, an OAuth 2.0 / OpenID Connect identity provider (the samples use Microsoft Entra ID claim names)

## Contributing

Issues and pull requests are welcome. Please open an issue first for larger changes, keep each pull request focused on one sample, and make sure `dotnet test` passes.

## License

[MIT](LICENSE)
