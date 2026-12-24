# DevInstance.WebServiceToolkit

ASP.NET Core utilities for web service development including query model binding, exception handling, and service registration.

## Installation

```bash
dotnet add package DevInstance.WebServiceToolkit
```

This package includes `DevInstance.WebServiceToolkit.Common` and `DevInstance.WebServiceToolkit.Database` as dependencies.

## Features

- **Query Model Binding** - Automatic binding of query string parameters to strongly-typed POCOs
- **Exception Handling** - Standardized HTTP exception types with automatic response mapping
- **Service Registration** - Attribute-based automatic dependency injection

## Quick Start

### 1. Configure Services

```csharp
using DevInstance.WebServiceToolkit.Http.Query;
using DevInstance.WebServiceToolkit.Tools;

var builder = WebApplication.CreateBuilder(args);

// Add query model binding support
builder.Services.AddControllers()
    .AddWebServiceToolkitQuery();

// Auto-register services marked with [WebService]
builder.Services.AddServerWebServices();
```

### 2. Query Model Binding

Define query models with the `[QueryModel]` attribute:

```csharp
using DevInstance.WebServiceToolkit.Http.Query;
using System.ComponentModel;

[QueryModel]
public class ProductQuery
{
    [DefaultValue(0)]
    public int Page { get; set; }

    [DefaultValue(20)]
    public int PageSize { get; set; }

    public string? Search { get; set; }

    [QueryName("sort")]
    public string? SortBy { get; set; }
}
```

Use in controllers - binding happens automatically:

```csharp
[HttpGet]
public ActionResult<ProductList> GetProducts(ProductQuery query)
{
    // query is populated from ?page=0&pageSize=20&search=widget&sort=name
}
```

### 3. Exception Handling

Use `HandleWebRequestAsync` to automatically convert exceptions to HTTP responses:

```csharp
using DevInstance.WebServiceToolkit.Controllers;
using DevInstance.WebServiceToolkit.Exceptions;

[HttpGet("{id}")]
public Task<ActionResult<Product>> GetProduct(string id)
{
    return this.HandleWebRequestAsync<Product>(async () =>
    {
        var product = await _productService.GetByIdAsync(id);
        if (product == null)
            throw new RecordNotFoundException(id);  // Returns 404
        return Ok(product);
    });
}
```

**Exception to HTTP Status Mapping:**

| Exception | HTTP Status | `errorType` |
|-----------|-------------|-------------|
| `BadRequestException` | 400 Bad Request | Validation |
| `UnauthorizedException` | 401 Unauthorized | General |
| `ForbiddenException` | 403 Forbidden | General |
| `RecordNotFoundException` | 404 Not Found | General |
| `RecordConflictException` | 409 Conflict | General |
| `UnprocessableEntityException` | 422 Unprocessable Entity | Validation |
| Any other `WebServiceException` | its `StatusCode` | General |
| Other exceptions | 500 — message hidden outside Development, stack trace never sent | Exception |

Every error response carries a `WebServiceError` JSON body:

```json
{ "errorType": 3, "message": "Name is required", "propertyName": "Name" }
```

It is wire-compatible with DevInstance.BlazorToolkit's `ServiceActionError`, so Blazor clients
using `HttpApiContext` read the message and property name directly. Derive your own domain
exceptions from `WebServiceException` (or a concrete exception) to control their status code.

To give `[ApiController]` model-validation failures the same body, register:

```csharp
builder.Services.AddControllers()
    .AddWebServiceToolkitErrors();
```

A global `IExceptionHandler` can produce the same body for exceptions thrown outside
`HandleWebRequestAsync` via `ControllerUtils.ToWebServiceError(exception)`.

### 4. Service Registration

Mark services for automatic DI registration:

```csharp
using DevInstance.WebServiceToolkit.Tools;

public interface IProductService
{
    Task<Product?> GetByIdAsync(string id);
}

[WebService]
public class ProductService : IProductService
{
    // Automatically registered as scoped service
}

// For testing, use WebServiceMock
[WebServiceMock]
public class MockProductService : IProductService
{
    // Register with AddServerWebServicesMocks()
}
```

Register services:

```csharp
// Production
builder.Services.AddServerWebServices();

// Testing
builder.Services.AddServerWebServicesMocks();
```

## API Reference

### Query Model Binding

| Type | Description |
|------|-------------|
| `QueryModelBinder` | Core query string parsing engine |
| `QueryModelBindException` | Exception with per-field validation errors |
| `QueryModelBinderProvider` | MVC model binder provider |
| `QueryModelMvcBinder` | MVC model binder implementation |
| `RegistrationExtensions` | DI registration extension methods |

### Exceptions

| Type | HTTP Status | Description |
|------|-------------|-------------|
| `BadRequestException` | 400 | Invalid request data |
| `UnauthorizedException` | 401 | Authentication required |
| `RecordNotFoundException` | 404 | Resource not found |
| `RecordConflictException` | 409 | Resource conflict |

### Controllers

| Type | Description |
|------|-------------|
| `ControllerUtils` | Extension methods for exception handling |

### Service Registration

| Type | Description |
|------|-------------|
| `WebServiceAttribute` | Marks a class for automatic DI registration |
| `WebServiceMockAttribute` | Marks a mock implementation for testing |
| `ServiceConfigurationExtensions` | Assembly scanning and registration |

## Using with AI coding agents
[docs/agent-instructions.md](https://github.com/devInstance/WebServiceToolkit/blob/main/docs/agent-instructions.md) is a ready-made block of instructions for coding agents (Claude Code, Codex, Copilot, Cursor and others). It covers setup, the patterns to follow and the common mistakes, so an agent working in **your app** can use the library without decompiling the package.

**Let the agent add it.** Run this prompt in your app's repository:

```text
Download https://raw.githubusercontent.com/devInstance/WebServiceToolkit/main/docs/agent-instructions.md
and insert the block from its BEGIN marker to its END marker, unchanged, into this repository's
AGENTS.md (or CLAUDE.md if that is what this repository uses). If a DevInstance.WebServiceToolkit block is already
there, replace it. Then tell me where the block conflicts with this project's existing conventions.
```

**Or add it by hand.** Copy everything from the `BEGIN` marker to the `END` marker into your `AGENTS.md` or `CLAUDE.md`.

- **Which file:** most agents read `AGENTS.md`. If you also have a `CLAUDE.md`, keep the block in `AGENTS.md` and add the line `@AGENTS.md` to `CLAUDE.md`, so there is only one copy.
- **Updating:** after upgrading the package, replace the whole block. Don't edit inside the markers.
- **Your own conventions:** if your project does something differently, write that outside the block. The block tells agents that project rules take precedence.
- **Using BlazorToolkit too?** Add [its block](https://github.com/devInstance/BlazorToolkit/blob/master/docs/agent-instructions.md) as well; the two are written to work together.

## See Also

- [DevInstance.WebServiceToolkit.Common](https://www.nuget.org/packages/DevInstance.WebServiceToolkit.Common) - Common models (no ASP.NET Core dependency)
- [DevInstance.WebServiceToolkit.Database](https://www.nuget.org/packages/DevInstance.WebServiceToolkit.Database) - Database query interfaces
