# WebServiceToolkit Usage Guide

A step-by-step tutorial and reference for building ASP.NET Core web APIs with WebServiceToolkit: query model binding, attribute-based service registration, standardized errors, paginated list responses with search highlights, and fluent database query objects.

This guide covers **DevInstance.WebServiceToolkit 10.3.4**, **.Common 10.4.1** and **.Database 10.0.2** on .NET 10.

## Table of Contents

- [Packages](#packages)
- [Tutorial: Build a Products API](#tutorial-build-a-products-api)
  - [Step 1: Create the Project](#step-1-create-the-project)
  - [Step 2: Configure Program.cs](#step-2-configure-programcs)
  - [Step 3: Define the Models](#step-3-define-the-models)
  - [Step 4: Define the Query Model](#step-4-define-the-query-model)
  - [Step 5: Write a Database Query Object](#step-5-write-a-database-query-object)
  - [Step 6: Write the Service](#step-6-write-the-service)
  - [Step 7: Write the Controller](#step-7-write-the-controller)
  - [Step 8: Try It](#step-8-try-it)
  - [Step 9: Add Search Highlights](#step-9-add-search-highlights)
  - [Step 10: Call It from Blazor](#step-10-call-it-from-blazor)
- [Query Model Binding](#query-model-binding)
- [Service Registration](#service-registration)
- [Exception Handling](#exception-handling)
- [Pagination Support](#pagination-support)
- [Database Query Interfaces](#database-query-interfaces)
  - [Reusing List Logic Across Services](#reusing-list-logic-across-services)
- [Upgrading from ModelList and ModelItem](#upgrading-from-modellist-and-modelitem)
- [API Reference](#api-reference)

---

## Packages

| Package | Contents | Depends on |
|---------|----------|------------|
| `DevInstance.WebServiceToolkit` | Query model binder, `ControllerUtils`, HTTP exceptions, `WebServiceError`, `[WebService]` registration | ASP.NET Core, Common, Database, LogScope |
| `DevInstance.WebServiceToolkit.Common` | `IModelItem`, `IModelList<T>`, `IModelListHighlights`, `HighlightRange`, `ModelListResult`, `[QueryModel]`, `[QueryName]`, `IdGenerator` | nothing (safe to share with a Blazor WASM client) |
| `DevInstance.WebServiceToolkit.Database` | `IModelQuery`, `IQPageable`, `IQSearchable`, `IQSortable`, `Paginate()` | nothing |

```bash
dotnet add package DevInstance.WebServiceToolkit           # server: brings in the other two
dotnet add package DevInstance.WebServiceToolkit.Common    # shared model / client projects
```

Put your DTOs and query models in a project that references only **Common**, so a Blazor WebAssembly client (for example one built with [DevInstance.BlazorToolkit](https://github.com/devInstance/BlazorToolkit)) can share them.

---

## Tutorial: Build a Products API

We build a small product catalog API with paging, sorting, search, search highlights and consistent error responses. The data lives in EF Core's in-memory provider so the tutorial runs as-is; swap in your real provider later.

### Step 1: Create the Project

```bash
dotnet new webapi -n Catalog --use-controllers
cd Catalog
dotnet add package DevInstance.WebServiceToolkit
dotnet add package Microsoft.EntityFrameworkCore.InMemory
```

### Step 2: Configure Program.cs

```csharp
using DevInstance.WebServiceToolkit.Controllers;
using DevInstance.WebServiceToolkit.Http.Query;
using DevInstance.WebServiceToolkit.Tools;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers()
    .AddWebServiceToolkitQuery()    // binds [QueryModel] classes from the query string
    .AddWebServiceToolkitErrors();  // [ApiController] validation 400s use the WebServiceError body

builder.Services.AddDbContext<CatalogDbContext>(o => o.UseInMemoryDatabase("catalog"));

builder.Services.AddServerWebServices(); // registers every [WebService] class in this assembly

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    CatalogDbContext.Seed(scope.ServiceProvider.GetRequiredService<CatalogDbContext>());
}

app.MapControllers();
app.Run();
```

Three toolkit calls:

- `AddWebServiceToolkitQuery()` inserts the query model binder ahead of MVC's default binders.
- `AddWebServiceToolkitErrors()` makes automatic model-validation failures return the same error body as everything else.
- `AddServerWebServices()` scans **the calling assembly** for `[WebService]` classes and registers them as scoped services.

### Step 3: Define the Models

The item DTO implements `IModelItem` (a string `Id`). The list response is **your own class** implementing `IModelList<T>`; the toolkit no longer ships a concrete list type.

```csharp
using DevInstance.WebServiceToolkit.Common.Model;

public class Product : IModelItem
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public decimal Price { get; set; }
}

public class ProductList : IModelList<Product>
{
    public int TotalCount { get; set; }      // items across all pages
    public int PagesCount { get; set; }
    public int Page { get; set; }            // zero-based
    public int Count { get; set; }           // items on this page
    public string[] SortOrder { get; set; } = [];  // "+Name" ascending, "-Name" descending
    public string Search { get; set; } = string.Empty;
    public Product[] Items { get; set; } = [];
}
```

And the EF Core context with some seed data. `IdGenerator.New()` produces a short, URL-safe public id:

```csharp
using DevInstance.WebServiceToolkit.Common.Tools;
using Microsoft.EntityFrameworkCore;

public class CatalogDbContext(DbContextOptions<CatalogDbContext> options) : DbContext(options)
{
    public DbSet<Product> Products => Set<Product>();

    public static void Seed(CatalogDbContext db)
    {
        if (db.Products.Any()) return;
        string[] categories = ["Tools", "Garden", "Kitchen"];
        for (var i = 1; i <= 45; i++)
        {
            db.Products.Add(new Product
            {
                Id = IdGenerator.New(),
                Name = $"{(i % 3 == 0 ? "Blue" : "Red")} Widget {i}",
                Category = categories[i % categories.Length],
                Price = 5 + i,
            });
        }
        db.SaveChanges();
    }
}
```

> In a real app keep EF entities and DTOs separate and map between them. One class is used here to keep the tutorial short.

### Step 4: Define the Query Model

A `[QueryModel]` class is filled from the query string. The property names below are exactly the parameters BlazorToolkit's `.Top()`, `.Page()`, `.Search()` and `.Sort(key, isAsc)` send, so the API works with a BlazorToolkit client unchanged.

```csharp
using DevInstance.WebServiceToolkit.Http.Query;
using System.ComponentModel;

[QueryModel]
public class ProductListParams
{
    [DefaultValue(10)]
    public int Top { get; set; }            // ?top=10    page size

    [DefaultValue(0)]
    public int Page { get; set; }           // ?page=0    zero-based

    public string? Search { get; set; }     // ?search=blue

    public string? SortBy { get; set; }     // ?sortBy=Price

    [DefaultValue(true)]
    public bool Asc { get; set; }           // ?asc=false

    public string[]? Categories { get; set; } // ?categories=Tools,Garden
}
```

Binding is case-insensitive, `[DefaultValue]` applies when a parameter is missing, and arrays come from comma-separated values. See [Query Model Binding](#query-model-binding) for all supported types.

### Step 5: Write a Database Query Object

The Database package defines small interfaces for a fluent, cloneable *query object* that keeps data access out of the service. You implement them over your ORM, and add your own filters and execution methods:

```csharp
using DevInstance.WebServiceToolkit.Common.Tools;
using DevInstance.WebServiceToolkit.Database.Queries;
using Microsoft.EntityFrameworkCore;

public class ProductQuery :
    IModelQuery<Product, ProductQuery>,
    IQPageable<ProductQuery>,
    IQSearchable<ProductQuery>,
    IQSortable<ProductQuery>
{
    private readonly CatalogDbContext db;
    private IQueryable<Product> query;
    private int skip;
    private int take = int.MaxValue;

    public ProductQuery(CatalogDbContext db) : this(db, db.Products, 0, int.MaxValue, string.Empty, true) { }

    private ProductQuery(CatalogDbContext db, IQueryable<Product> query, int skip, int take, string sortedBy, bool isAsc)
    {
        this.db = db;
        this.query = query;
        this.skip = skip;
        this.take = take;
        SortedBy = sortedBy;
        IsAsc = isAsc;
    }

    // IModelQuery: create and persist
    public Product CreateNew() => new() { Id = IdGenerator.New() };
    public async Task AddAsync(Product record) { db.Products.Add(record); await db.SaveChangesAsync(); }
    public async Task UpdateAsync(Product record) { db.Products.Update(record); await db.SaveChangesAsync(); }
    public async Task RemoveAsync(Product record) { db.Products.Remove(record); await db.SaveChangesAsync(); }
    public ProductQuery Clone() => new(db, query, skip, take, SortedBy, IsAsc);

    // IQPageable
    public ProductQuery Skip(int value) { skip = value; return this; }
    public ProductQuery Take(int value) { take = value; return this; }

    // IQSearchable
    public ProductQuery ByPublicId(string id) { query = query.Where(p => p.Id == id); return this; }
    public ProductQuery Search(string search)
    {
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.ToLower();
            query = query.Where(p => p.Name.ToLower().Contains(term) || p.Category.ToLower().Contains(term));
        }
        return this;
    }

    // IQSortable
    public string SortedBy { get; private set; }
    public bool IsAsc { get; private set; }
    public ProductQuery SortBy(string column, bool isAsc)
    {
        SortedBy = column;
        IsAsc = isAsc;
        query = column switch
        {
            nameof(Product.Price) => isAsc ? query.OrderBy(p => p.Price) : query.OrderByDescending(p => p.Price),
            nameof(Product.Category) => isAsc ? query.OrderBy(p => p.Category) : query.OrderByDescending(p => p.Category),
            _ => isAsc ? query.OrderBy(p => p.Name) : query.OrderByDescending(p => p.Name),
        };
        return this;
    }

    // Domain filters and execution: not part of the interfaces, add what you need
    public ProductQuery InCategories(string[]? categories)
    {
        if (categories is { Length: > 0 })
            query = query.Where(p => categories.Contains(p.Category));
        return this;
    }

    public Task<int> CountAsync() => query.CountAsync();
    public Task<Product[]> ToArrayAsync() => query.Skip(skip).Take(take).ToArrayAsync();
    public Task<Product?> FirstOrDefaultAsync() => query.FirstOrDefaultAsync();
}
```

`Clone()` matters: count on one copy, page on another, and never mutate a shared instance. The interfaces only fix the shape of the query object; how it filters and executes is up to you.

### Step 6: Write the Service

Mark the service `[WebService]`; it is registered (scoped) against each interface it implements. Services **throw** toolkit exceptions for expected failures; the controller turns them into HTTP responses.

```csharp
using DevInstance.WebServiceToolkit.Common.Tools;
using DevInstance.WebServiceToolkit.Database.Queries.Extensions;
using DevInstance.WebServiceToolkit.Exceptions;
using DevInstance.WebServiceToolkit.Tools;

public interface IProductService
{
    Task<ProductList> GetListAsync(ProductListParams p);
    Task<Product> GetAsync(string id);
    Task<Product> CreateAsync(Product input);
    Task<Product> UpdateAsync(string id, Product input);
    Task DeleteAsync(string id);
}

[WebService]
public class ProductService(CatalogDbContext db) : IProductService
{
    private const int MaxPageSize = 100;

    private ProductQuery NewQuery() => new(db);

    public async Task<ProductList> GetListAsync(ProductListParams p)
    {
        if (p.Top < 1 || p.Top > MaxPageSize)
            throw new BadRequestException($"top must be between 1 and {MaxPageSize}", nameof(p.Top));

        var query = NewQuery()
            .Search(p.Search ?? string.Empty)
            .InCategories(p.Categories)
            .SortBy(p.SortBy ?? nameof(Product.Name), p.Asc);

        var total = await query.Clone().CountAsync();             // count before paging
        var items = await query.Clone().Paginate(p.Top, p.Page).ToArrayAsync();

        return ModelListResult.CreateList<ProductList, Product>(
            items,
            totalCount: total,
            top: p.Top,
            page: p.Page,
            sortOrder: [(query.IsAsc ? "+" : "-") + query.SortedBy],
            search: p.Search ?? string.Empty);
    }

    public async Task<Product> GetAsync(string id) =>
        await NewQuery().ByPublicId(id).FirstOrDefaultAsync()
        ?? throw new RecordNotFoundException(id);

    public async Task<Product> CreateAsync(Product input)
    {
        if (string.IsNullOrWhiteSpace(input.Name))
            throw new BadRequestException("Name is required", nameof(Product.Name));
        if (input.Price <= 0)
            throw new UnprocessableEntityException("Price must be positive", nameof(Product.Price));

        var query = NewQuery();
        var product = query.CreateNew();
        product.Name = input.Name;
        product.Category = input.Category;
        product.Price = input.Price;
        await query.AddAsync(product);
        return product;
    }

    public async Task<Product> UpdateAsync(string id, Product input)
    {
        var product = await GetAsync(id);  // throws 404 if missing
        product.Name = input.Name;
        product.Category = input.Category;
        product.Price = input.Price;
        await NewQuery().UpdateAsync(product);
        return product;
    }

    public async Task DeleteAsync(string id) => await NewQuery().RemoveAsync(await GetAsync(id));
}
```

`ModelListResult.CreateList<TList, T>` fills the list envelope: it computes `PagesCount` from `totalCount` and `top`, and clamps `Page` into range. `Paginate(size, page)` applies `Skip(page * size).Take(size)` with zero-based pages.

Only `InCategories` in `GetListAsync` is specific to products; the page-size check, search, sort, count, paging and `CreateList` are the same for every entity. [Reusing List Logic Across Services](#reusing-list-logic-across-services) moves them into one shared method.

### Step 7: Write the Controller

Wrap each action in `HandleWebRequestAsync`. It catches any exception and returns the matching status code with a `WebServiceError` body, so actions contain no try/catch:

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
        this.HandleWebRequestAsync<Product>(async () =>
        {
            var product = await service.CreateAsync(input);
            return CreatedAtAction(nameof(Get), new { id = product.Id }, product);
        });

    [HttpPut("{id}")]
    public Task<ActionResult<Product>> Update(string id, Product input) =>
        this.HandleWebRequestAsync<Product>(async () => Ok(await service.UpdateAsync(id, input)));

    [HttpDelete("{id}")]
    public Task<ActionResult<bool>> Delete(string id) =>
        this.HandleWebRequestAsync<bool>(async () =>
        {
            await service.DeleteAsync(id);
            return Ok(true);
        });
}
```

Put `[FromQuery]` on `[QueryModel]` parameters. The binder works from the `[QueryModel]` attribute alone, but without `[FromQuery]` an `[ApiController]` action infers a body parameter, and one that also takes a body DTO fails at startup. Pass an `IScopeLog` (from DevInstance.LogScope) as the second argument of `HandleWebRequestAsync` to log errors: 5xx at error level, other errors at info level.

### Step 8: Try It

```bash
dotnet run
```

```bash
# First page, 5 per page, cheapest first
curl "http://localhost:5000/api/products?top=5&page=0&sortBy=Price&asc=true"

# Search and filter by category
curl "http://localhost:5000/api/products?search=blue&categories=Tools,Garden"
```

```json
{
  "totalCount": 15,
  "pagesCount": 2,
  "page": 0,
  "count": 10,
  "sortOrder": ["+Name"],
  "search": "blue",
  "items": [ { "id": "k3f…", "name": "Blue Widget 12", "category": "Tools", "price": 17 } ]
}
```

Errors all have the same shape:

```bash
curl -i "http://localhost:5000/api/products/nope"
# HTTP/1.1 404 Not Found
# {"errorType":2,"message":"Record not found: nope","propertyName":null}

curl -i -X POST "http://localhost:5000/api/products" -H "Content-Type: application/json" \
     -d '{"name":"Lamp","category":"Home","price":0}'
# HTTP/1.1 422 Unprocessable Entity
# {"errorType":3,"message":"Price must be positive","propertyName":"Price"}
```

`errorType` is `3` (Validation) for 400 and 422, `2` (General) for other handled errors and `1` (Exception) for 500. An unhandled exception never leaks a stack trace; its message is included only in the Development environment.

### Step 9: Add Search Highlights

Clients such as BlazorToolkit's `HDataGrid` can mark which part of each value matched the search. The server sends match positions next to the unchanged items: implement `IModelListHighlights` on the list class (Common 10.4.0+).

```csharp
public class ProductList : IModelList<Product>, IModelListHighlights
{
    // ... IModelList<Product> properties from step 3 ...

    // item id -> property name -> match ranges; null when the list was not searched
    public Dictionary<string, Dictionary<string, HighlightRange[]>>? Highlights { get; set; }
}
```

Fill it in the service, after the page has been loaded so ranges match exactly what is sent:

```csharp
var list = ModelListResult.CreateList<ProductList, Product>(items, total, p.Top, p.Page,
    [(query.IsAsc ? "+" : "-") + query.SortedBy], p.Search ?? string.Empty);

if (!string.IsNullOrWhiteSpace(p.Search))
{
    list.Highlights = items.ToDictionary(i => i.Id, i => new Dictionary<string, HighlightRange[]>
    {
        [nameof(Product.Name)] = Matches(i.Name, p.Search),
        [nameof(Product.Category)] = Matches(i.Category, p.Search),
    });
}
return list;

static HighlightRange[] Matches(string value, string search)
{
    var ranges = new List<HighlightRange>();
    for (var i = value.IndexOf(search, StringComparison.OrdinalIgnoreCase); i >= 0;
         i = value.IndexOf(search, i + search.Length, StringComparison.OrdinalIgnoreCase))
    {
        ranges.Add(new HighlightRange(i, search.Length));
    }
    return ranges.ToArray();
}
```

Rules:

- `Start`/`Length` are UTF-16 offsets into the value **as sent**, after any server-side formatting.
- Inner keys are C# property names (`nameof(Product.Name)`). Dictionary keys are not camel-cased by System.Text.Json, so the client looks up the same name.
- Only include items on the current page.

`HighlightRange.Segments(text, ranges)` splits a string into matched and unmatched parts for rendering; clients detect support with `list is IModelListHighlights`.

The older `CreateList(..., useSearchMarkup: true)` option instead rewrites matching string values with `<mark>` tags. It changes the data and requires the client to render HTML, so prefer highlight ranges for new code.

### Step 10: Call It from Blazor

Because the models live in Common and the parameter names follow BlazorToolkit's conventions, a [DevInstance.BlazorToolkit](https://github.com/devInstance/BlazorToolkit) WASM client can call the API directly:

```csharp
// Client service (BlazorToolkit)
public Task<ServiceActionResult<ProductList?>> GetProductsAsync(int top, int page, string? search, string sortBy, bool asc) =>
    ServiceUtils.HandleWebApiCallAsync(async l =>
    {
        var api = Api.Get().Top(top).Page(page).Sort(sortBy, asc);
        if (!string.IsNullOrEmpty(search)) api = api.Search(search);
        return await api.ExecuteAsync<ProductList>();
    });
```

BlazorToolkit reads the `WebServiceError` body of a failed response into its `ServiceActionError`: `errorType` values are numerically identical, and `propertyName` lets it put validation messages on the right form field. `HDataGrid<Product>` can bind the returned `ProductList` straight away and renders the highlights from step 9.

---

## Query Model Binding

Mark a class `[QueryModel]` and use it as an action parameter. Register once with `AddControllers().AddWebServiceToolkitQuery()` (or `services.AddWebServiceToolkitQuery()`, or `options.UseWebServiceToolkitQuery()` inside `AddControllers(options => ...)`).

| Feature | Example |
|---------|---------|
| Scalars: `string`, `bool`, `int`, `long`, `decimal`, `double`, `Guid`, `DateTime`, `DateOnly`, `TimeOnly` | `?page=1&date=2026-01-15` |
| Enums (case-insensitive) | `?status=active` |
| Nullable types | `int?` stays `null` when absent |
| Arrays and `IEnumerable<T>` / `List<T>` (comma-separated) | `?ids=1,2,3` |
| `[DefaultValue(x)]` | value used when the parameter is missing |
| `[QueryName("q")]` | maps `?q=` onto the property |
| Other types | converted through their `TypeConverter` |

Binding errors go to `ModelState`; with `[ApiController]` and `AddWebServiceToolkitErrors()` they come back as a 400 `WebServiceError`. Outside MVC, bind directly:

```csharp
var query = QueryModelBinder.Bind<ProductListParams>(Request);            // throws QueryModelBindException
if (!QueryModelBinder.TryBind<ProductListParams>(Request, out var q, out var errors)) { /* errors: name -> message */ }
```

Details: [query-model-binding.md](query-model-binding.md).

## Service Registration

| Attribute | Registered by | Lifetime |
|-----------|---------------|----------|
| `[WebService]` | `AddServerWebServices()` | Scoped |
| `[WebServiceMock]` | `AddServerWebServicesMocks()` | Scoped |

Each marked class is registered against **every interface it implements**, or as itself if it has none. The parameterless overloads scan the **calling assembly**; pass an assembly to scan another one: `AddServerWebServices(typeof(ProductService).Assembly)`.

Use `[WebServiceMock]` for fakes and choose at startup:

```csharp
if (builder.Environment.IsDevelopment())
    builder.Services.AddServerWebServicesMocks();
else
    builder.Services.AddServerWebServices();
```

Details: [service-registration.md](service-registration.md).

## Exception Handling

| Exception | Status | `errorType` | `propertyName` |
|-----------|--------|-------------|----------------|
| `BadRequestException` | 400 | Validation (3) | optional |
| `UnauthorizedException` | 401 | General (2) | |
| `ForbiddenException` | 403 | General (2) | |
| `RecordNotFoundException` | 404 | General (2) | |
| `RecordConflictException` | 409 | General (2) | |
| `UnprocessableEntityException` | 422 | Validation (3) | optional |
| your subclass of `WebServiceException` | any | Validation for 400/422, else General | optional |
| any other exception | 500 | Exception (1) | |

```csharp
public class PaymentRequiredException(string message) : WebServiceException(402, message);
```

- `HandleWebRequestAsync<T>` / `HandleWebRequest<T>` (on `ControllerBase`) convert exceptions to responses.
- `AddWebServiceToolkitErrors()` gives `[ApiController]` model-validation 400s the same body; the first invalid property becomes `propertyName`.
- For exceptions outside controllers (middleware, an `IExceptionHandler`), `ControllerUtils.ToWebServiceError(exception, includeUnhandledMessage)` returns the same `(StatusCode, WebServiceError)` pair.

Details: [exception-handling.md](exception-handling.md).

## Pagination Support

`IModelList<T>` is the list envelope; you implement it once per item type or generically:

```csharp
public class PagedList<T> : IModelList<T>
{
    public int TotalCount { get; set; }
    public int PagesCount { get; set; }
    public int Page { get; set; }
    public int Count { get; set; }
    public string[] SortOrder { get; set; } = [];
    public string Search { get; set; } = string.Empty;
    public T[] Items { get; set; } = [];
}
```

| Helper | Result |
|--------|--------|
| `ModelListResult.CreateList<TList, T>(items, totalCount, top, page, sortOrder, search, useSearchMarkup)` | Full envelope; `PagesCount` from `totalCount / top`, `Page` clamped to range |
| `ModelListResult.SingleItemList<TList, T>(item)` | One-item list |

Conventions: pages are zero-based; `SortOrder` entries are `"+Field"` / `"-Field"` with array order as priority; set `Search` to the applied search text. Add `IModelListHighlights` for search highlights ([step 9](#step-9-add-search-highlights)).

Details: [pagination.md](pagination.md).

## Database Query Interfaces

| Interface | Members |
|-----------|---------|
| `IModelQuery<T, D>` | `T CreateNew()`, `AddAsync(T)`, `UpdateAsync(T)`, `RemoveAsync(T)`, `D Clone()` |
| `IQPageable<T>` | `T Skip(int)`, `T Take(int)` |
| `IQSearchable<T, K>` / `IQSearchable<T>` (string key) | `T ByPublicId(K)`, `T Search(string)` |
| `IQSortable<T>` | `T SortBy(string column, bool isAsc)`, `SortedBy`, `IsAsc` |
| `IQPageableExtensions.Paginate(size, page)` | `Skip(page * size).Take(size)`; no-op when `size` is null or 0 |

The interfaces are ORM-agnostic and define no execution methods: add `ToArrayAsync()`, `CountAsync()` and domain filters to your query class, as in [step 5](#step-5-write-a-database-query-object). Always `Clone()` before branching a query.

Details: [database-queries.md](database-queries.md).

### Reusing List Logic Across Services

`IQPageable`, `IQSearchable` and `IQSortable` are separate interfaces on purpose: a helper method can constrain its query type to exactly the capabilities it uses, and then work with the query object of **any** entity that has them. The interfaces define no execution methods, because those depend on your ORM, so add one small interface of your own for them:

```csharp
using DevInstance.WebServiceToolkit.Common.Model;
using DevInstance.WebServiceToolkit.Common.Tools;
using DevInstance.WebServiceToolkit.Database.Queries;
using DevInstance.WebServiceToolkit.Database.Queries.Extensions;
using DevInstance.WebServiceToolkit.Exceptions;

// Execution depends on the ORM, so it is not part of the toolkit's interfaces
public interface IQExecutable<TItem>
{
    Task<int> CountAsync();
    Task<TItem[]> ToArrayAsync();
}

public static class ListQueryExtensions
{
    public const int MaxPageSize = 100;

    public static async Task<TList> ToModelListAsync<TList, TItem, TQuery>(
        this TQuery query, int top, int page, string? search, string sortBy, bool asc)
        where TList : IModelList<TItem>, new()
        where TQuery : IModelQuery<TItem, TQuery>, IQPageable<TQuery>, IQSearchable<TQuery>, IQSortable<TQuery>, IQExecutable<TItem>
    {
        if (top < 1 || top > MaxPageSize)
            throw new BadRequestException($"top must be between 1 and {MaxPageSize}", "Top");

        var sorted = query.Search(search ?? string.Empty).SortBy(sortBy, asc);  // IQSearchable, IQSortable

        var total = await sorted.Clone().CountAsync();                           // IModelQuery, IQExecutable
        var items = await sorted.Clone().Paginate(top, page).ToArrayAsync();     // IQPageable, IQExecutable

        return ModelListResult.CreateList<TList, TItem>(
            items,
            totalCount: total,
            top: top,
            page: page,
            sortOrder: [(sorted.IsAsc ? "+" : "-") + sorted.SortedBy],
            search: search ?? string.Empty);
    }
}
```

Add `IQExecutable<Product>` to `ProductQuery` from [step 5](#step-5-write-a-database-query-object) (it already has `CountAsync()` and `ToArrayAsync()`), and the service's list method shrinks to the one filter that is specific to products:

```csharp
public Task<ProductList> GetListAsync(ProductListParams p) =>
    NewQuery()
        .InCategories(p.Categories)
        .ToModelListAsync<ProductList, Product, ProductQuery>(
            p.Top, p.Page, p.Search, p.SortBy ?? nameof(Product.Name), p.Asc);
```

`CustomerService`, `OrderService` and the rest call the same method with their own list and query types. An entity without search uses the same idea with a helper constrained to `IQPageable` and `IQSortable` only; that is why the capabilities are not one big interface.

The service now depends only on its query object, not on the `DbContext`. To unit test it without a database, put the query behind an interface and let the service get it from a factory injected in the constructor instead of calling `new ProductQuery(db)`; the test's factory returns a mock.

## Upgrading from ModelList and ModelItem

`ModelItem`, `ModelList<T>`, the `ModelList<T>`-returning `ModelListResult` overloads, and `ModelList<T>`'s `SortBy`, `IsAsc`, `Filter` and `Fields` properties are `[Obsolete]` (since 10.3.0).

1. Replace `: ModelItem` with `: IModelItem` and add `public string Id { get; set; }`.
2. Define your own list class implementing `IModelList<T>` (copy `PagedList<T>` above).
3. Call `CreateList<YourList, T>(...)` / `SingleItemList<YourList, T>(...)`.
4. Replace `SortBy`/`IsAsc` with `SortOrder = ["+Name"]`.

The JSON shape of the core list properties does not change.

## API Reference

### Common (`DevInstance.WebServiceToolkit.Common`)

| Type | Namespace | Description |
|------|-----------|-------------|
| `IModelItem` | `.Common.Model` | DTO with a string `Id` |
| `IModelList<T>` | `.Common.Model` | Paged, sorted, searched list envelope |
| `IModelListHighlights` | `.Common.Model` | Optional search highlight ranges per item and property |
| `HighlightRange` | `.Common.Model` | One match (`Start`, `Length`); `Segments()` for rendering |
| `ModelListResult` | `.Common.Tools` | `CreateList`, `SingleItemList` |
| `IdGenerator` | `.Common.Tools` | `New()`, `FromGuid(Guid)`: short lowercase public ids |
| `QueryModelAttribute`, `QueryNameAttribute` | `.Http.Query` | Query model binding markers |
| `ModelItem`, `ModelList<T>` | `.Common.Model` | *Obsolete* |

### Main (`DevInstance.WebServiceToolkit`)

| Type | Namespace | Description |
|------|-----------|-------------|
| `RegistrationExtensions` | `.Http.Query` | `AddWebServiceToolkitQuery()`, `UseWebServiceToolkitQuery()` |
| `QueryModelBinder` | `.Http.Query` | `Bind<T>()`, `TryBind<T>()` |
| `QueryModelBindException` | `.Http.Query` | Thrown by `Bind<T>()`, carries the error dictionary |
| `ControllerUtils` | `.Controllers` | `HandleWebRequestAsync<T>()`, `HandleWebRequest<T>()`, `ToWebServiceError()` |
| `ErrorRegistrationExtensions` | `.Controllers` | `AddWebServiceToolkitErrors()` |
| `WebServiceError`, `WebServiceErrorType` | `.Controllers` | Error body; numbering matches BlazorToolkit's `ServiceActionErrorType` |
| `WebServiceException` and subclasses | `.Exceptions` | See [Exception Handling](#exception-handling) |
| `WebServiceAttribute`, `WebServiceMockAttribute`, `ServiceConfigurationExtensions` | `.Tools` | Attribute-based registration |

### Database (`DevInstance.WebServiceToolkit.Database`)

| Type | Namespace | Description |
|------|-----------|-------------|
| `IModelQuery<T, D>`, `IQPageable<T>`, `IQSearchable<T, K>`, `IQSearchable<T>`, `IQSortable<T>` | `.Database.Queries` | Query object interfaces |
| `IQPageableExtensions` | `.Database.Queries.Extensions` | `Paginate()` |
