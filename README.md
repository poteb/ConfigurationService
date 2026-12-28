


# ConfigurationService

Application configuration taken to the next level.

- Centralized and shared application configuration.
- Fetch configuration through an API.
- Frontend Blazor app to manage the configurations.

## Overview

The Configuration Service enables applications to:
- Store sensitive configuration values (connection strings, API keys, secrets) outside of source control
- Manage environment-specific configurations centrally
- Use template-based configuration with reference patterns
- Merge local and remote configuration sources seamlessly
- Write fully resolved configuration to parsed output files for debugging

### The reason behind it
I don't like configuration-as-code. I should never be forced to release my application to make a change to a setting. Not even if the changes to settings is done in the release pipeline, i.e. Octopus Deploy or Azure DevOps. I just don't like it.
I prefer a system where I can make the changes on the fly, test them and still have version control. This is what this service can offer.

### Creator's note
I've so far created everything here myself. But I'd be happy to get your (yes you!) view on this.

It can at first be hard to wrap your head around the concepts described below. Here you'll see that configuration isn't static anymore.

## Middleware Installation

Install the NuGet package in your project:

```bash
dotnet add package pote.Configuration.Middleware
```

## Quick Start

### 1. Add the Configuration Service URL to appsettings.json

Create environment-specific appsettings files with the Configuration Service URL:

**appsettings.Development.json:**
```json
{
  "ConfigurationServiceApiUrl": "http://your-config-server:port"
}
```

**appsettings.Production.json:**
```json
{
  "ConfigurationServiceApiUrl": "http://your-config-server:port"
}
```

### 2. Configure in Program.cs

Add the Configuration Service during application startup:

```csharp
using pote.Config.Middleware;
using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);

// Add Configuration Service
AddConfiguration(builder);

var app = builder.Build();
app.Run();

static void AddConfiguration(WebApplicationBuilder builder)
{
    var environmentName = builder.Environment.EnvironmentName;

    try
    {
        // Read the environment-specific appsettings file
        var envAppsettingsContent = File.ReadAllText($"appsettings.{environmentName}.json");

        // Parse to extract the Configuration Service URL
        var appSettingsJsonDoc = JsonDocument.Parse(envAppsettingsContent);
        var configurationApiUrl = appSettingsJsonDoc.RootElement
            .GetProperty("ConfigurationServiceApiUrl")
            .GetString() ?? throw new InvalidOperationException("ConfigurationServiceApiUrl not found");

        // Configure the Configuration Service client
        var configSettings = new BuilderConfiguration
        {
            Application = "YourApplicationName",
            Environment = environmentName,
            WorkingDirectory = "",
            RootApiUri = configurationApiUrl
        };

        // Fetch and merge configuration from the service
        _ = builder.Configuration
            .AddConfigurationFromApi(
                configSettings,
                envAppsettingsContent,
                () => new HttpClient(),
                (message, ex) => Console.WriteLine($"Error: {message}", ex))
            .Result;
    }
    catch (Exception ex)
    {
        Console.WriteLine($"Error reading app settings. Environment: {environmentName}", ex);
        throw;
    }
}
```

### 3. Alternative: Worker Service Configuration

For background services or workers, use the `ConfigureAppConfiguration` method:

```csharp
var builder = Host.CreateApplicationBuilder(args);
var environmentName = builder.Environment.EnvironmentName;
var folder = AppContext.BaseDirectory;

builder.Configuration.Sources.Clear();
builder.Configuration.AddJsonFile("appsettings.json", optional: false);
builder.Configuration.AddJsonFile($"appsettings.{environmentName}.json", optional: false);

builder.Configuration.ConfigureAppConfiguration((hostingContext, config) =>
{
    var envAppsettingsContent = File.ReadAllText($"appsettings.{environmentName}.json");
    var appSettingsJsonDoc = JsonDocument.Parse(envAppsettingsContent);
    var configurationApiUrl = appSettingsJsonDoc.RootElement
        .GetProperty("ConfigurationServiceApiUrl")
        .GetString() ?? "unknown";

    var configSettings = new BuilderConfiguration
    {
        Application = "YourServiceName",
        Environment = environmentName,
        WorkingDirectory = folder,
        RootApiUri = configurationApiUrl
    };

    _ = config.AddConfigurationFromApi(
        configSettings,
        envAppsettingsContent,
        () => new HttpClient(),
        (s, ex) => Console.WriteLine(s, ex))
    .Result;
});

var host = builder.Build();
host.Run();
```

## Reusability

It's all about reusability and having a great overview of your application configuration.

The configurations are split into smaller parts and linked together. This makes it possible to reuse the same configuration across multiple applications. It also makes it easier to manage the configurations.

![Basic usage](/documentation/BasicOverview.png)

Example with JSON:

![Example with JSON](/documentation/JsonFlow.png)

## JSON Reference ($ref)
The configurations are stored as JSON files. The JSON reference syntax is used to link the configurations together. 
The reference syntax is `$ref:<path>#<json-property>`. The path is relative to the current configuration file. The json-property is optional and if omitted the entire content of the referenced configuration is used.

Let's look at an example.
Our application *Super Goofy's Super Goobers* has a standard configuration that needs a SQL Server connection string and some RabbitMQ server settings:

##### *Base-configuration (v1):*
    {
      "ConnectionStrings": {
        "Default": "Data Source=dbserver;Initial Catalog=myDb;User Id=sa;Password=SuperNinjaPassword"
      },
      "RabbitMQ": {
        "Server":"MyMqServer",
        "Port":5672,
        "Username":"Goofy",
        "Password":"EpicHeroPassword"
      }
    }
Other applications might need a connection to the same database, and since we hate repeating ourselves (DRY), we move the SQL Server connection string to it's own configuration and reference it from the base-configuration:
##### *ConnectionStrings:*
    {
      "DefaultConnection":"Data Source=dbserver;Initial Catalog=myDb;User Id=sa;Password=SuperNinjaPassword",
      "AnotherConnection":"Server=dbserver;Database=yourDb;Trusted_Connection=True"
    }
##### *Base-configuration (v2):*
    {
      "ConnectionStrings": {
        "Default": "$ref:ConnectionStrings#DefaultConnection"
      },
      "RabbitMQ": {
        "Server":"MyMqServer",
        "Port":5672,
        "Username":"Goofy",
        "Password":"EpicHeroPassword"
      }
    }

*$ref:ConnectionStrings#Default* is a JSON reference pointing to ConnectionStrings configuration's Default value. When an application is requesting Base-Configuration from the API, the engine will see this reference, pull the content from ConnectionStrings.Default and replace the reference with the value. The returned output looks like Base-configuration v1.

You now know the basics of how this works. But we can go a bit deeper with the RabbitMQ settings.
Just like the SQL connection we can move the entire block to its own configuration.
##### *RabbitMQ:*
    {
      "Server": "MyMqServer",
      "Port": 5672,
      "Username": "Goofy",
      "Password": "EpicHeroPassword"
    }
##### *Base-configuration (v3):*
    {
      "ConnectionStrings": {
        "Default": "$ref:ConnectionStrings#DefaultConnection"
      },
      "RabbitMQ": "$ref:RabbitMQ#"
    }

*$ref:RabbitMQ#* points to the RabbitMQ configuration, but notice that there is nothing after the hash (#). This takes the entire content of the RabbitMQ configuration instead of just the value of the json property. Again the output looks like Base-configuration v1.
But we can to even better. What if each application has it's own login? Let's move the username and password to another configuration.
##### *RabbitMQ-Login:*
    {
      "Username":"Goofy",
      "Password":"EpicHeroPassword"
    }
##### *RabbitMQ:*
    {
      "Server": "MyMqServer",
      "Port": 5672,
      "Username": "$ref:RabbitMQ-Login#Username",
      "Password": "$ref:RabbitMQ-Login#Password"
    }
But as it is now, every application will get the same configuration output because there's nothing that separates an application from another. Each application need to have it's own *RabbitMQ-Login* configuration, but they have to have the same name for the reference from *RabbitMQ* to work. This is done by saving multiple *RabbitMQ-Login* configurations but connected to different applications.

*Note: Each application must be added to a list of application via the admin page.*

First we connect the existing *RabbitMQ-Login* to our application.
##### *RabbitMQ-Login • Application: Super Goofy's Super Goobers:*
    (application: Super Goofy's Super Goobers)
    {
      "Username":"Goofy",
      "Password":"EpicHeroPassword"
    }
It looks the same, but it's connected to our application.
Here's a *RabbitMQ-Login* for another application:
##### *RabbitMQ-Login • Application: More Gold for Scrooge:*
    (application: More Gold for Scrooge)
    {
      "Username":"Scrooge",
      "Password":"LuckyCoin"
    }
Both application use the same base configuration, but the results differ.
##### *Base-configuration • Application: Super Goofy's Super Goobers:*
    {
      "ConnectionStrings": {
        "Default": "Data Source=dbserver;Initial Catalog=myDb;User Id=sa;Password=SuperNinjaPassword"
      },
      "RabbitMQ": {
        "Server":"MyMqServer",
        "Port":5672,
        "Username":"Goofy",
        "Password":"EpicHeroPassword"
      }
    }

##### *Base-configuration • Application: More Gold for Scrooge:*
    {
      "ConnectionStrings": {
        "Default": "Data Source=dbserver;Initial Catalog=myDb;User Id=sa;Password=SuperNinjaPassword"
      },
      "RabbitMQ": {
        "Server":"MyMqServer",
        "Port":5672,
        "Username":"Scrooge",
        "Password":"LuckyCoin"
      }
    }
The only difference is the username and password for RabbitMQ. If we later create another application that has a similar configuration we only need to create a new *RabbitMQ-Login* configuration and link it to our application. If our new application needs the AnotherConnection SQL connection string we just reference that instead, or create a third one.

Besides different applications it's also required to link all configurations to an environment. This makes it possible to use the same set of configurations across different environments. It could be different test environments and development. An example could be *ConnectionStrings* where we want to use a different Default connection string when debugging our application.
##### *ConnectionStrings • Environments: Test1:*
    {
      "DefaultConnection":"Data Source=dbserver;Initial Catalog=myDbTest1;User Id=sa;Password=SuperNinjaPassword",
      "AnotherConnection":"Server=dbserver;Database=yourDb;Trusted_Connection=True"
    }
##### *ConnectionStrings • Environments: Test2:*
    {
      "DefaultConnection":"Data Source=dbserver;Initial Catalog=myDbTest2;User Id=sa;Password=SuperNinjaPassword",
      "AnotherConnection":"Server=dbserver;Database=yourDb;Trusted_Connection=True"
    }
##### *ConnectionStrings • Environments: Development:*
    {
      "DefaultConnection":"Data Source=.;Initial Catalog=myDb;Trusted_Connection=True",
      "AnotherConnection":"Server=dbserver;Database=yourDb;Trusted_Connection=True"
    }
Here we use the same SQL Server instance for our test environments but different databases. And locally we use "." and a trusted connection. The base configuration remains unchanged.

### "Base" naming convention
If the name of the json property being processed is named *base* or *Base* the result of the reference replaces the whole key-value pair.
Let's look at a standard appsettings.json file.
##### *appsettings.json:*

    {
      "ConnectionStrings": {
        "Default": "Data Source=dbserver;Initial Catalog=myDb;User Id=sa;Password=SuperNinjaPassword"
      },
      "RabbitMQ": {
        "Server": "MyMqServer",
        "Port": 5672,
        "Username": "Goofy",
        "Password": "EpicHeroPassword"
      }
    }

We could change this to

    {
      "ConnectionStrings": {
        "Default": "$ref:ConnectionStrings#DefaultConnection"
      },
      "RabbitMQ": "$ref:RabbitMQ#"
    }

But instead we use a base-reference

    {
      "base":"$ref:base-configuration"
    }

which results in 

    {
      "ConnectionStrings": {
        "Default": "Data Source=dbserver;Initial Catalog=myDb;User Id=sa;Password=SuperNinjaPassword"
      },
      "RabbitMQ": {
        "Server": "MyMqServer",~~~~
        "Port": 5672,
        "Username": "Goofy",
        "Password": "EpicHeroPassword"
      }
    }
The *base* key is gone from the original *appsettings.json* and replaced with the result of the reference.
This works because the name of the json property is *base* or *Base*.

## Key vault (secrets)
If you have sensitive information that you don't want to store in the configuration files you can use the built-in key vault. Secrets are stored as key/value pairs, scoped to applications and environments just like configurations, and encrypted at rest with the same `EncryptionSettings.JsonEncryptionKey`.

The important thing to understand is that **secrets are never part of a resolved configuration**. A configuration can *reference* a secret, but the secret's value is only fetched by the client application, at runtime, on first use.

### The `$refs:` syntax
A configuration value references a secret with `$refs:SecretName#` (note the plural **refs** — `$ref:` is for configurations, `$refs:` is for secrets):

    {
      "RabbitMQ": {
        "Username": "Goofy",
        "Password": "$refs:RabbitMqPassword#"
      }
    }

Unlike `$ref:`, the server-side parser does **not** resolve `$refs:` — there is no property path after the `#` because a secret is a single value. When the middleware fetches the configuration, the value arrives as the literal string `$refs:RabbitMqPassword#`. Think of it as a promise: "the real value can be fetched under this name when you need it."

### How a secret gets resolved
1. The client application binds the resolved configuration as usual; secret-referencing properties hold the literal `$refs:...#` string.
2. On first read of such a property, `ISecretResolver.ResolveSecret(value)` is called. It strips the `$refs:` wrapper (a bare secret name also works) and POSTs `{SecretName, Application, Environment}` to Config.Api's `/Secrets` endpoint, authenticated with the `X-API-Key` header.
3. The API looks up the secret for that application/environment, decrypts it, and returns the plain value.
4. The value is cached in the property — each secret is resolved once and only once per process. This might change in the future to not keep secrets in memory, but that would couple clients more tightly to the configuration service.

So resolution = one HTTP call, made lazily by the client. Nothing else is required.

### The `[Secret]` attribute — optional convenience
The `SecretAttribute` is **not** needed to resolve secrets. It is only a marker that triggers a source generator (`Config.Middleware.Secrets`) which writes the lazy resolve-once property for you.

Mark a field on a `partial` class:

    public partial class MyConfiguration
    {
        [Secret]
        private string _secret1 = "";
    }

The generator adds the property and the resolver hook:

    public partial class MyConfiguration : ISecretSettings
    {
        private bool _isSecret1Resolved;
        public string Secret1
        {
            get
            {
                if (!this._isSecret1Resolved)
                {
                    this._secret1 = SecretResolver.ResolveSecret(this._secret1);
                }
                this._isSecret1Resolved = true;
                return this._secret1;
            }
            set => this._secret1 = value;
        }

        public ISecretResolver SecretResolver { get; set; }
    }

You can write exactly the same property by hand and skip the attribute and the generator entirely — see `MySecrets2` in `src/Config.Middleware/Config.Middleware.TestApi/MySecrets.cs` for a manual example next to a generated one. You can also just take an `ISecretResolver` and call `ResolveSecret("$refs:MySecret#")` (or `ResolveSecretAsync`) directly.

### Wiring it up
Register the resolver and the settings class at startup:

    var configSettings = builder.Services.AddBuilderConfiguration("MyApp", "Development", apiUri, "");
    await builder.AddConfigurationFromApi(configSettings, appsettingsJson, apiKey, (_, _) => { });
    var secretsResolver = builder.Services.AddSecretsResolver(configSettings, apiKey);
    builder.Services.AddSecretConfiguration<MyConfiguration>(builder.Configuration, secretsResolver);

`AddSecretsResolver` creates the `SecretResolver` (with the API key on its HTTP client) and `AddSecretConfiguration` binds the configuration section to your class and injects the resolver into its `SecretResolver` property.

### Summary
| | `$ref:` (configuration) | `$refs:` (secret) |
|---|---|---|
| Resolved by | Config.Api at fetch time | Client at first use |
| Path after `#` | Property path (empty = whole config) | Always empty — secrets are single values |
| Appears in resolved JSON | As the referenced value | As the literal `$refs:Name#` string |
| Requires `[Secret]` | — | No — it only triggers code generation |

The admin UI's configuration editor autocompletes both: configuration names (and property paths) after `$ref:`, secret names after `$refs:`.

## Admin UI
![Basic usage](/documentation/AdminUi1.png)
Here is an example of a configuration in the Admin UI.

A configuration has a name which is also it's key. It's used to reference the configuration from other configurations. A configuration can have multiple sections, where each section is for one or more environment and applications.

The blue box shows the configuration for the *Development* environment and several applications.

The green box shows the configuration for the *Test02* environment and the same applications.

There is not reference in this example, but it's referenced by another configuration, the *Base-DeliveryNotesApi* configuration. You can see this to the right of the name field.

## Storage
The underlying storage is abstracted away from the JSON parser and admin API, which means it's relatively easy to change it. **SQL Server is the primary data provider** (and the default; see ADR-0005) — set `SqlServer:ConnectionString` and run the scripts in `src/Config.DataProvider.SqlServer/CreateScripts/` in order. A file-based provider still exists (`DataProvider: "File"`) but is considered legacy and does not support admin login.

## Middleware
*Config.Middleware* contains an extension method for calling and adding the generated configuration to .NET's configuration builder. `IConfigurationBuilder` if .NET Standard and `WebApplicationBuilder` for .NET 6 applications.

If the call to the API fails it will try to load a previously generated configuration file instead. If this fails a `FileNotFoundException` is thrown.

## Security

- **Config.Api** (middleware-facing): API-key authentication via the `X-API-Key` header. Keys are managed on the admin page.
- **Admin API + admin page**: user login (see below). The old static admin API key is gone.

### Admin login

The admin page requires a login. Authentication is database-backed (SQL Server provider required) with revocable sessions — no IdentityServer/ADFS/OIDC dependency (the architecture supports adding OIDC providers later, see ADR-0002).

**First run / claiming an instance.** When the user store is empty, the instance seeds a bootstrap user `guest` / `guest`. Guest can do exactly one thing: create the first administrator. Log in as guest immediately after deployment, create your own admin user (you'll be logged in as it right away), and the guest user is deleted — permanently, until the user store is empty again.

- **Users are invite-only**: an admin enters a username + role and gets a single-use link (valid 7 days) to hand over; the invitee sets their own password. No email infrastructure.
- **Roles**: `Admin` (user management plus everything else) and `User` (everything except user management). The last active admin can never be deleted or demoted.
- **Password reset**: an admin generates a one-time reset link. Redeeming it revokes all of the user's existing sessions. Logged-in users can change their own password.
- **Password policy**: at least 16 characters with an uppercase letter, a lowercase letter, a digit, and a special character.
- **Deleting users**: soft delete by default (restorable, username stays reserved); permanent delete is an explicit second step. Deleting a user ends their sessions immediately.
- **Disaster recovery** (last admin locked out): delete all rows in the `Users` table and restart the Admin API — the guest user is reborn.
- **Audit log**: user management, logins, and failed login attempts are recorded in the `AuditLog` table with the acting username and action.
- Login endpoints are rate-limited per IP. Sessions last 8 hours (configurable via `Auth:SessionLifetimeHours`).

### Adding an auth provider

Authentication is pluggable (ADR-0002): the app authorizes purely on claims (`name`, `role`, and a `guest` claim only the local provider issues). To add a provider (e.g. OIDC for ADFS/IdentityServer/Entra), implement `IAuthProviderSetup` in the Admin API — it contributes service registrations, an authentication handler, and anonymous provider metadata served by `GET api/auth/provider`, which the SPA uses to adapt its login UI. An OIDC provider is validation-only: no user table, no guest, no local endpoints.

## Connect an AI agent

The Admin API has an MCP endpoint at `/mcp` (Streamable HTTP). AI agents — Claude Code and Claude Desktop — can use it to read configurations and to propose and apply changes, acting as you, with your role, through a **personal access token**. Other MCP clients that speak Streamable HTTP and can send a static `Authorization` header may work too, but are not tested.

### Prerequisites

- The Admin API runs with `DataProvider: "SqlServer"` and `Auth:Provider: "Local"` (tokens are a Local-provider feature, see ADR-0006).
- The operator has turned MCP on: `Mcp:Enabled: true` in the Admin API's appsettings (default `false`). When MCP is off, `/mcp` and the token endpoints answer 404 and the Access tokens page is hidden.
- For an agent to change anything, an Admin has turned on **Agents may write** (Environments page) for every environment the change affects. It is off by default. With no environment on, agents can only read (and make changes that affect no environment's resolved output).

### Create a token

1. In the admin page, open the user menu → **Access tokens** → **Create token**.
2. Give it a name (letters, digits, `.` `-` `_`, at most 50), a scope (`read` or `read+write`) and an expiry (1–90 days, default 30). You can have at most 10 tokens.
3. Copy the value (it starts with `cpat_`). It is shown **once**; only its hash is stored. If you lose it, use **Regenerate** (new value, same name and scope).

Treat the value like a password: anyone who has it can act as you on `/mcp` until it expires or is revoked.

### Claude Code

```bash
claude mcp add --transport http configservice https://<admin-api>/mcp --header "Authorization: Bearer cpat_…"
```

### Claude Desktop

Claude Desktop's local MCP configuration starts stdio servers, so it reaches `/mcp` through a local stdio-to-HTTP bridge that adds the header, for example the `mcp-remote` npm package. Add this to `claude_desktop_config.json` and restart Claude Desktop:

```json
{
  "mcpServers": {
    "configservice": {
      "command": "npx",
      "args": [
        "mcp-remote",
        "https://<admin-api>/mcp",
        "--header",
        "Authorization:${AUTH_HEADER}"
      ],
      "env": {
        "AUTH_HEADER": "Bearer cpat_…"
      }
    }
  }
}
```

- Why the header value is in `env`: on Windows, Claude Desktop and `npx` do not keep an argument that contains spaces in one piece, so `"Authorization: Bearer cpat_…"` in `args` arrives split and the server answers 401. `mcp-remote` puts the value of `AUTH_HEADER` in place of `${AUTH_HEADER}` (its README, section "custom headers", documents this form). Write `Authorization:${AUTH_HEADER}` without a space after the colon. The form works on macOS and Linux too.
- The token value sits in plain text in that file — keep the file private.
- The connection runs from your machine, so the Admin API only needs to be reachable on your internal network.
- Claude Desktop's built-in remote connectors are **not** supported: they connect from Anthropic's infrastructure and expect OAuth.

### Install the agent skill

The `configservice` skill tells an agent how to do configuration work with these tools: find which configuration owns a value, show the diff and wait for your approval before a change, and take a tested change to production. It is in [`skills/configservice`](skills/configservice/SKILL.md). Install it for Claude Code (needs Node.js 22.20 or later):

```bash
npx skills@latest add poteb/ConfigurationService -g -a claude-code universal -s configservice -y
```

`universal` makes one copy of the files that other agents can share; the skill is tested with Claude Code only. The CLI sends anonymous usage data unless `DISABLE_TELEMETRY=1` is set. Start a new session after the installation. To update the skill, run `npx skills@latest update configservice -g`. The skill gives instructions only; the server rules in [What agents can and cannot do](#what-agents-can-and-cannot-do) apply with and without it.

### Tools

Read tools (scope `read` or `read+write`):

| Tool | What it does |
|---|---|
| `list_configurations` | Lists configurations (optional name `filter`): id, name, active/encrypted flags, section count, covered applications and environments, version, last author. |
| `list_applications` | Lists applications (id, name). |
| `list_environments` | Lists environments (id, name, `agentsMayWrite`). |
| `get_configuration` | One configuration (`name` or `id`) with its sections as stored (references unresolved). |
| `resolve_configuration` | Resolves a configuration (`name` or `id`) for one `application` and `environment`, as a middleware client gets it, plus any resolution problems. |
| `find_references` | Which configurations reference this one (directly and transitively) and which it references. |
| `list_secret_names` | Names of the secrets that `$refs:` can refer to (names only). |
| `get_configuration_history` | The current state and the history entries of a configuration (`page`, `pageSize` up to 50), with author and change note. |

Write tools (scope `read+write`):

| Tool | What it does |
|---|---|
| `preview_change` | Previews a create (`newName`, `sections`) or an update (`name` or `id`, `expectedVersion`, `sections`, optional `newName` to rename) with an optional `changeNote` (at most 200 characters). Returns the affected environments, a JSON-path diff of the resolved output per affected configuration, any refusals and — when the change can be applied — a `changeId`. Changes no data. |
| `preview_revert` | Previews a revert of a whole configuration (`name` or `id`, `expectedVersion`) to one history entry (`historyId`). Same result as `preview_change`. |
| `apply_change` | Applies a previewed change (`changeId`). Every check runs again. |

`sections` is the complete new section list: a section with an `id` keeps that section, a section without `id` is new, and an existing section that is left out is deleted (soft delete, as the admin UI does it).

### What agents can and cannot do

- **Preview before apply.** A change is always previewed first. The preview's `changeId` can be used once, by the same token, within 15 minutes. Your MCP client asks you to approve each `apply_change` call — that prompt is the human gate, so read the diff before you approve. (A client set to auto-approve `apply_change` removes that gate; the server-side rules below still apply.)
- **No secret values, no encrypted content.** `list_secret_names` gives names only. Values from encrypted configurations show as `<encrypted: Name#path>`; encrypted configurations show no JSON, and encrypted history entries show metadata only. Agents cannot create or change encrypted configurations.
- **No deletes and no flag changes.** Agents cannot delete configurations or change a configuration's active flag or encryption flags. They cannot write secrets, applications, environments, users, API keys or settings, and cannot edit or delete history.
- **Environment limit.** A change is refused unless every environment whose resolved output it changes has **Agents may write** on.
- **Version check.** An update or revert names the `expectedVersion`. If anyone (an agent or a human in the admin UI) saved the configuration since, or something the preview depends on changed (a referencing configuration, an environment flag, …), the apply is refused: read again and preview again.
- **New-problem rule.** A change that adds a new resolution problem (a broken `$ref`, an overlapping section, …) in any application/environment pair is refused. Problems that already existed do not block.
- **Audit.** Every agent change is saved with an audit row and shows in the admin UI history as `<user> (token: <token name>)`.

### Troubleshooting

| Symptom | Cause | Fix |
|---|---|---|
| 401 (Claude Code may instead show an OAuth discovery error) | The token expired, was revoked or regenerated, or its user was deleted | Create or regenerate a token and update the `Authorization` header in your client configuration |
| 404 on `/mcp` | MCP is off on this Admin API (`Mcp:Enabled` is `false`, or the auth provider is not `Local`) | Ask the operator |
| 403 on `/mcp` | The request has an `Origin` header that is not in `Mcp:AllowedOrigins` | Use a client that sends no `Origin` header (Claude Code and Claude Desktop do not), or ask the operator to allow the origin |
| 429 | Rate limit: more than 60 requests per minute for one token (or from one IP without a valid token) | Wait a minute |

### Revoke a token

Open the user menu → **Access tokens** and click **Revoke** on the token; it stops working at once. Admins see every user's tokens (name, owner, last used) on the **All users** tab and can revoke them there. Deleting a user or redeeming a password-reset link also deletes that user's tokens.

### Operator settings

```json
"Mcp": {
  "Enabled": false,
  "AllowedOrigins": [],
  "RequestsPerMinute": 60
}
```

- `Enabled` — the rollout switch (default `false`). MCP is on only when this is `true` and `Auth:Provider` is `Local`; the Admin API then logs `MCP endpoint enabled at /mcp` at startup, and a warning when no environment has "Agents may write" on. With MCP on, the Admin API refuses to start unless `DataProvider` is `SqlServer`.
- `AllowedOrigins` — origins allowed to call `/mcp` (exact match, case-insensitive). A request without an `Origin` header passes; leave the list empty unless a browser-based client needs access.
- `RequestsPerMinute` — fixed-window limit on `/mcp`, per token and per client IP (default 60).

Turning MCP off keeps existing tokens in the database; they work again when MCP is turned back on (unless expired).

## Build and Deployment

The Configuration Service consists of three main components that need to be built and hosted separately:

### Prerequisites
- .NET 7.0 SDK or later
- A shared file system location accessible by both APIs (for file-based storage)

### Component Overview

1. **Configuration API (Config.Api)** - The API that middleware clients contact to resolve configuration requests
2. **Admin API (Config.Admin.Api)** - The backend API for managing configurations
3. **Admin Client (Config.Admin.WebClient)** - The Svelte (SvelteKit) frontend for managing configurations

### 1. Configuration API (Config.Api)

This API handles configuration resolution requests from applications using the middleware.

**Build:**
```bash
cd src/Config.Api
dotnet build
```

**Configuration (appsettings.json):**
```json
{
  "FileDatabase": {
    "Directory": "C:\\ConfigurationDatabase"
  },
  "EncryptionSettings": {
    "JsonEncryptionKey": "YourSecure32ByteEncryptionKey!!"
  }
}
```

**Run:**
```bash
dotnet run --urls "http://localhost:5146"
```

**Publish:**
```bash
dotnet publish -c Release -o ./publish
```

**Important:** The `FileDatabase.Directory` must point to the same location used by the Admin API.

### 2. Admin API (Config.Admin.Api)

This API provides endpoints for the Admin Client to create, read, update, and delete configurations.

**Build:**
```bash
cd src/Config.Admin.Api
dotnet build
```

**Configuration (appsettings.json):**
```json
{
  "DataProvider": "SqlServer",
  "SqlServer": {
    "ConnectionString": "Data Source=.;Database=ConfigurationService;Integrated Security=true;Encrypt=False"
  },
  "Auth": {
    "Provider": "Local",
    "SessionLifetimeHours": 8,
    "InviteLifetimeDays": 7
  },
  "Mcp": {
    "Enabled": false,
    "AllowedOrigins": []
  },
  "WithOrigins": [
    "http://localhost:5071"
  ],
  "EncryptionSettings": {
    "JsonEncryptionKey": "YourSecure32ByteEncryptionKey!!"
  }
}
```

**Run:**
```bash
dotnet run --urls "http://localhost:34246"
```

**Publish:**
```bash
dotnet publish -c Release -o ./publish
```

**Important:**
- The `FileDatabase.Directory` must point to the same location used by the Configuration API
- The `WithOrigins` array should include the URL where the Admin Client will be hosted
- The `JsonEncryptionKey` must match the key used by the Configuration API
- `Mcp:Enabled` turns on the MCP endpoint for AI agents (default `false`); see [Connect an AI agent](#connect-an-ai-agent)

### 3. Admin Client (Config.Admin.WebClient)

This is the Svelte (SvelteKit) frontend for managing configurations through a web interface. It builds to plain static files — no server runtime is required.

**Build:**
```bash
cd src/Config.Admin.WebClient
npm install
npm run build
```
The static site is written to `src/Config.Admin.WebClient/build/`. Convenience scripts live in `build/` at the repo root (`build-admin-client.cmd`, `run-admin-client.cmd`, `build-and-run-admin.cmd`, `pack-admin-client.cmd`).

**Configuration (static/config.json, deployed next to index.html):**
```json
{
  "adminApiUrl": "http://localhost:34246"
}
```
The file is fetched at runtime, so the same build can be deployed to any environment by swapping `config.json`.

**Run (dev server on http://localhost:5071):**
```bash
npm run dev
```

**API types:** TypeScript DTO types are generated from the Admin API's OpenAPI spec and committed. Regenerate after changing the Admin API (requires the Admin API running locally):
```bash
npm run gen:api
```

The build output can be hosted on any static file server. A `web.config` with the SPA fallback rewrite for IIS ships with the build; other servers need an equivalent rewrite of unknown paths to `index.html`.

### Deployment Checklist

1. Create the SQL Server database and run the scripts in `src/Config.DataProvider.SqlServer/CreateScripts/` in order (on upgrades, run only the new ones — they are numbered)
2. Point both APIs at the database via `SqlServer:ConnectionString`
3. Generate a secure 32-byte encryption key and use the same key in both APIs
4. Configure the Admin API's CORS settings to allow the Admin Client origin
5. Update the Admin Client's `config.json` with the correct Admin API URL
6. Start the Configuration API first
7. Start the Admin API second
8. Deploy and access the Admin Client
9. **Claim the instance**: log in as `guest`/`guest` and create your admin user immediately

### Upgrading from the API-key version

- The Admin API no longer accepts `X-API-Key`; humans log in, scripts call `POST api/auth/login` first
- Remove `apiKey` from the Admin Client's `config.json`
- Run the new `CreateScripts` (`15_Users.sql`–`19_AlterAuditLog_AddUsernameAndAction.sql`) on the existing database
- The default `DataProvider` is now `SqlServer`; file-based deployments must migrate to use admin login

### Upgrading to the MCP version

1. Run the new `CreateScripts` `20_PersonalAccessTokens.sql`–`23_AlterAuditLog_AddTokenName.sql` first. They are additive and safe to run twice; the running old binary keeps working against the new schema.
2. Deploy the new Admin API and Admin Client with `Mcp:Enabled: false`. Admin UI saves now record the author and a version number.
3. Turn MCP on where you want agents (`Mcp:Enabled: true`), and have an Admin turn on "Agents may write" only for the environments where agents may change things.

**Roll back.** The old binary does not know Personal Access Tokens: a password reset or a user delete done while the old binary runs does not remove that user's tokens. So:

1. Before you restore the old binary, set `Mcp:Enabled: false`, so that the new binary, when it is deployed again, does not accept the old tokens at once.
2. When you turn MCP on again after a rollback, first delete all tokens (`DELETE FROM [PersonalAccessTokens]`), so no token outlives a reset or delete done during the rollback. Users then create new tokens.

### Upgrading to the environment color groups

1. Run `25_AlterEnvironments_AddColorGroup.sql` first. It is additive and safe to run twice; the running old binaries keep working against the new schema.
2. Deploy the Admin API, then the Admin Client. Config.Api does not read the column and needs no deploy for this.
3. Set the color group of each environment on the Environments page. Until then every environment is neutral (`None`).

To roll back, restore the old binaries and leave the column.

### Correcting migrated history times

Only for a SQL Server database that an older `Config.SqlMigration` filled from the file provider: its Version history shows "Replaced at" times that are 1 or 2 hours too late, or the time of the migration. `24_FixMigratedHistoryTimes.sql` corrects them. It does not depend on a deploy and is safe to run again.

1. Run the script as it is. The default is a preview: it changes nothing and shows the rows that it would change, and the migrated rows with no safe value. Save the output: it has the old values, which a later run does not show again.
2. Set `@Apply = 1` in the script and run it again. Save this output too.

### Docker Deployment (Optional)

You can containerize each component using Docker. Example Dockerfile for the Configuration API:

```dockerfile
FROM mcr.microsoft.com/dotnet/aspnet:7.0 AS base
WORKDIR /app
EXPOSE 80

FROM mcr.microsoft.com/dotnet/sdk:7.0 AS build
WORKDIR /src
COPY ["Config.Api/Config.Api.csproj", "Config.Api/"]
RUN dotnet restore "Config.Api/Config.Api.csproj"
COPY . .
WORKDIR "/src/Config.Api"
RUN dotnet build "Config.Api.csproj" -c Release -o /app/build

FROM build AS publish
RUN dotnet publish "Config.Api.csproj" -c Release -o /app/publish

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "pote.Config.Api.dll"]
```

**Note:** When using Docker, ensure the configuration database directory is mounted as a volume accessible to both API containers.
