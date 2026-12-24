<!-- BEGIN DevInstance.WebServiceToolkit (10.3.x, Common 10.4.x, Database 10.0.x) agent instructions
     Copy everything from this line to the END marker into the consuming app's AGENTS.md or CLAUDE.md.
     When updating, replace the whole block. Source: https://github.com/devInstance/WebServiceToolkit/blob/main/docs/agent-instructions.md -->

## DevInstance.WebServiceToolkit

This app's ASP.NET Core API uses `DevInstance.WebServiceToolkit` (query binding, errors, service registration). It brings in `DevInstance.WebServiceToolkit.Common` (models, list envelope; the only package to reference from shared or WASM projects) and `DevInstance.WebServiceToolkit.Database` (query object interfaces). The three packages have independent version numbers. Do not decompile them; use the rules below, then the full docs:

- Usage guide, with a complete paged/searchable API: https://raw.githubusercontent.com/devInstance/WebServiceToolkit/main/docs/USAGE.md
- Query objects (EF Core example): https://raw.githubusercontent.com/devInstance/WebServiceToolkit/main/docs/database-queries.md

### Rules

- If this project's own instructions differ from this block, follow the project's.
- Request flow: controller action wrapped in `HandleWebRequestAsync` → `[WebService]` service → query object. Services return plain DTOs and **throw** toolkit exceptions for expected failures. Don't write try/catch, `NotFound()` or `BadRequest()` in actions.
- Models implement `IModelItem` (string `Id`). List responses are your own class implementing `IModelList<T>`, built with `ModelListResult.CreateList<TList, T>`.
- Page numbers are zero-based. `SortOrder` entries are `"+Name"` (ascending) or `"-Name"` (descending).
- Obsolete, don't use: `ModelItem`, `ModelList<T>`, and the one-type-argument `CreateList<T>` / `SingleItemList<T>`.
- `[QueryModel]` and `[QueryName]` ship in the Common package, but their namespace is `DevInstance.WebServiceToolkit.Http.Query`.

### Setup (`Program.cs`)

```csharp
using DevInstance.WebServiceToolkit.Controllers;
using DevInstance.WebServiceToolkit.Http.Query;
using DevInstance.WebServiceToolkit.Tools;

builder.Services.AddControllers()
    .AddWebServiceToolkitQuery()    // binds [QueryModel] classes from the query string
    .AddWebServiceToolkitErrors();  // [ApiController] validation 400s use the WebServiceError body
builder.Services.AddServerWebServices(); // registers the [WebService] classes of the CALLING assembly
```

- For services in another assembly use `AddServerWebServices(assembly)`. All are Scoped.
- A class with interfaces is registered under each interface and **not** under its own type, so inject the interface. A class without interfaces is injected directly.
- `[WebServiceMock]` + `AddServerWebServicesMocks()` do the same for mocks.

### Models (shared project, Common package only)

```csharp
using System.ComponentModel;
using DevInstance.WebServiceToolkit.Common.Model;
using DevInstance.WebServiceToolkit.Http.Query;

public class Product : IModelItem
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public decimal Price { get; set; }
}

public class ProductList : IModelList<Product>
{
    public int TotalCount { get; set; }
    public int PagesCount { get; set; }
    public int Page { get; set; }
    public int Count { get; set; }
    public string[] SortOrder { get; set; } = [];
    public string Search { get; set; } = string.Empty;
    public Product[] Items { get; set; } = [];
}

[QueryModel]
public class ProductListParams // ?top=10&page=0&search=blue&sortBy=Price&asc=false&categories=a,b
{
    [DefaultValue(10)] public int Top { get; set; }
    public int Page { get; set; }
    public string? Search { get; set; }
    public string? SortBy { get; set; }
    [DefaultValue(true)] public bool Asc { get; set; }
    public string[]? Categories { get; set; } // comma-separated
}
```

- `Top`, `Page`, `Search`, `SortBy`, `Asc` are the parameters BlazorToolkit's `.Top()`, `.Page()`, `.Search()`, `.Sort()` send. Keep these names. Matching ignores case; `[QueryName("x")]` renames a parameter.
- The `[DefaultValue]` literal must match the property type. `[DefaultValue(10)]` on a `decimal` property makes every request without that parameter fail with a 500; use a property initializer (`= 10m`) there.
- Supported: string, bool, int, long, decimal, double, Guid, DateTime, DateOnly (`yyyy-MM-dd`), TimeOnly, enums, their nullable forms, and arrays/`List<T>` of them. No nested objects.

### Service

```csharp
using DevInstance.WebServiceToolkit.Common.Tools;
using DevInstance.WebServiceToolkit.Database.Queries.Extensions; // Paginate
using DevInstance.WebServiceToolkit.Exceptions;
using DevInstance.WebServiceToolkit.Tools;

[WebService]
public class ProductService(CatalogDbContext db) : IProductService
{
    public async Task<ProductList> GetListAsync(ProductListParams p)
    {
        if (p.Top is < 1 or > 100)
            throw new BadRequestException("top must be between 1 and 100", nameof(p.Top));

        var query = new ProductQuery(db)
            .Search(p.Search ?? string.Empty)
            .SortBy(p.SortBy ?? nameof(Product.Name), p.Asc);

        var total = await query.Clone().CountAsync(); // count before paging
        var items = await query.Clone().Paginate(p.Top, p.Page).ToArrayAsync();

        return ModelListResult.CreateList<ProductList, Product>(
            items, totalCount: total, top: p.Top, page: p.Page,
            sortOrder: [(query.IsAsc ? "+" : "-") + query.SortedBy],
            search: p.Search ?? string.Empty);
    }

    public async Task<Product> GetAsync(string id) =>
        await new ProductQuery(db).ByPublicId(id).FirstOrDefaultAsync()
        ?? throw new RecordNotFoundException(id);

    public async Task<Product> CreateAsync(Product input)
    {
        if (string.IsNullOrWhiteSpace(input.Name))
            throw new BadRequestException("Name is required", nameof(Product.Name)); // shown on that form field

        var query = new ProductQuery(db);
        var product = query.CreateNew(); // new Product { Id = IdGenerator.New() }
        product.Name = input.Name;
        product.Price = input.Price;
        await query.AddAsync(product);
        return product;
    }

    public async Task DeleteAsync(string id) =>
        await new ProductQuery(db).RemoveAsync(await GetAsync(id));
}
```

- `ProductQuery` is a class you write per entity. It implements `IModelQuery<Product, ProductQuery>` (`CreateNew`, `AddAsync`, `UpdateAsync`, `RemoveAsync`, `Clone`), `IQPageable<ProductQuery>` (`Skip`, `Take`), `IQSearchable<ProductQuery>` (`ByPublicId`, `Search`) and `IQSortable<ProductQuery>` (`SortBy`, `SortedBy`, `IsAsc`), from `DevInstance.WebServiceToolkit.Database.Queries`. The package has no implementation and no execution methods: add `CountAsync`, `ToArrayAsync`, `FirstOrDefaultAsync` and filters yourself. Copy the shape from step 5 of USAGE.md.
- Query methods modify the instance. `Clone()` before counting and paging.
- `CreateList` doesn't page, sort or search; it only fills the envelope. Always pass `totalCount`, `top` and `page`, or it reports one page. Pass `sortOrder` and `search` too, or they are set to null.
- With no results, `CreateList` returns `Page = -1` and `PagesCount = 0`. Don't send that `Page` back as the next request's page.
- Don't use `useSearchMarkup: true`: it writes `<mark>` tags into the item objects, including tracked EF entities. For highlights implement `IModelListHighlights` on the list class (USAGE.md, step 9).

### Controller

```csharp
using DevInstance.WebServiceToolkit.Controllers;
using Microsoft.AspNetCore.Mvc;

[ApiController]
[Route("api/products")]
public class ProductsController(IProductService service) : ControllerBase
{
    [HttpGet]
    public Task<ActionResult<ProductList>> GetList([FromQuery] ProductListParams p) =>
        this.HandleWebRequestAsync<ProductList>(async () => Ok(await service.GetListAsync(p)));

    [HttpGet("{id}")]
    public Task<ActionResult<Product>> Get(string id) =>
        this.HandleWebRequestAsync<Product>(async () => Ok(await service.GetAsync(id)));

    [HttpPost]
    public Task<ActionResult<Product>> Create(Product input) =>
        this.HandleWebRequestAsync<Product>(async () => Ok(await service.CreateAsync(input)));

    [HttpDelete("{id}")]
    public Task<ActionResult<bool>> Delete(string id) =>
        this.HandleWebRequestAsync<bool>(async () =>
        {
            await service.DeleteAsync(id);
            return Ok(true); // not NoContent(): BlazorToolkit clients need a JSON body
        });
}
```

- The `this.` prefix is required: `HandleWebRequestAsync` is an extension method. Pass an `IScopeLog` as its second argument to log errors.
- Put `[FromQuery]` on `[QueryModel]` parameters. Without it ASP.NET infers a body parameter, and an action that also takes a body DTO fails at startup.
- Keep `[ApiController]`. Without it, invalid query values only end up in `ModelState` and the action still runs.

### Errors

Namespace `DevInstance.WebServiceToolkit.Exceptions`:

| Throw | Status | `errorType` |
|-------|--------|-------------|
| `BadRequestException(message, propertyName)` | 400 | 3 Validation |
| `UnauthorizedException()` | 401 | 2 General |
| `ForbiddenException()` | 403 | 2 General |
| `RecordNotFoundException(id)` | 404 | 2 General |
| `RecordConflictException(message)` | 409 | 2 General |
| `UnprocessableEntityException(message, propertyName)` | 422 | 3 Validation |
| any other exception | 500 | 1 Exception (message hidden outside Development) |

- The body is always `{ "errorType", "message", "propertyName" }` (`WebServiceError`). `RecordNotFoundException`, `RecordConflictException` and `UnauthorizedException` add their own prefix, so pass only the id or detail: `RecordNotFoundException("42")` gives `Record not found: 42`.
- For another status, derive from `WebServiceException(statusCode, message, propertyName)`.
- Outside controllers (middleware, `IExceptionHandler`) use `ControllerUtils.ToWebServiceError(exception)`.
- `errorType` must stay numeric for BlazorToolkit clients: don't add a global `JsonStringEnumConverter`.

<!-- END DevInstance.WebServiceToolkit agent instructions -->
