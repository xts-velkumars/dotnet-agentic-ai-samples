# MCP invoice server

A production-shaped Model Context Protocol (MCP) server in ASP.NET Core that lets an AI agent search and void invoices in a multi-tenant system, without trusting the agent.

Companion code for the article **Building a production-ready MCP server in .NET**.

## What it demonstrates

- **Tenant isolation:** the tenant comes from the validated access token (`tid` claim), never from a tool argument.
- **Least privilege:** `invoices.read` and `invoices.write` scopes, enforced per tool with `[Authorize]`. A read-only caller does not see `void_invoice` in `tools/list`.
- **Human in the loop:** `void_invoice` asks the user to confirm and give a reason through an elicitation form, using Multi Round-Trip Requests (MCP 2026-07-28). The `requestState` is encrypted and bound to tenant, user and invoice with ASP.NET Core Data Protection.
- **Stateless Streamable HTTP:** no session affinity, so any instance behind a load balancer can serve any request.
- **OAuth discovery:** unauthenticated requests get a `401` with a `resource_metadata` link to Protected Resource Metadata.
- **Per-user rate limiting** and capped result sizes.

## Versions

| Component | Version |
| --- | --- |
| .NET | 10.0 (LTS) |
| ModelContextProtocol.AspNetCore | 2.4.1 |
| MCP specification | 2026-07-28 (older clients supported by the SDK's fallback) |

## Project layout

```text
src/InvoiceMcp/
  Program.cs              Host wiring: authentication, authorization, rate limiting, MCP endpoint
  Data/TenantContext.cs   Tenant and user from the access token
  Data/InvoiceStore.cs    Store interface and in-memory demo implementation
  Tools/InvoiceTools.cs   search_invoices, get_invoice, void_invoice
tests/InvoiceMcp.Tests/   In-memory integration tests using a real MCP client
```

## Run the tests

```bash
cd samples/mcp-invoice-server
dotnet test
```

The tests host the real server with `WebApplicationFactory` and only swap token validation for locally signed test tokens. They cover the 401 challenge, tool visibility by scope, tenant isolation, and both the declined and accepted confirmation paths.

## Run against your identity provider

1. Register an API in your identity provider and expose two delegated scopes: `invoices.read` and `invoices.write`.
2. Set the values in `src/InvoiceMcp/appsettings.json` (or user secrets):

   | Setting | Example |
   | --- | --- |
   | `Auth:Authority` | `https://login.microsoftonline.com/<tenant-id>/v2.0` |
   | `Auth:Audience` | `api://<api-client-id>` |
   | `Mcp:PublicUrl` | `https://localhost:5001/mcp` |

3. Run the server:

   ```bash
   dotnet run --project src/InvoiceMcp
   ```

4. Add `https://localhost:5001/mcp` as an HTTP MCP server in your MCP host. It follows the `resource_metadata` link and starts the sign-in flow.

The demo store starts empty. Replace `InMemoryInvoiceStore` with your EF Core or Dapper implementation and keep the tenant filter in every query.

## Before production

- Persist Data Protection keys to shared storage and protect them with a key vault, so a confirmation started on one instance can finish on another.
- Write the void reason and user to an audit table in the same transaction as the status change.
- Use a distributed rate limiter or gateway limits for a global budget.
- Add OpenTelemetry tracing and log tool name, tenant and user on every call.

## License

[MIT](../../LICENSE)
