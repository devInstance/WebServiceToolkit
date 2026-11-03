using System.Text.Json;
using DevInstance.WebServiceToolkit.Common.Model;

namespace DevInstance.WebServiceToolkit.Common.Tests;

public class HighlightRangeTests
{
    private static string Render(string? text, params HighlightRange[] ranges) =>
        string.Concat(HighlightRange.Segments(text, ranges).Select(s => s.IsMatch ? $"[{s.Text}]" : s.Text));

    private class HighlightedList : IModelList<string>, IModelListHighlights
    {
        public int TotalCount { get; set; }
        public int PagesCount { get; set; }
        public int Page { get; set; }
        public int Count { get; set; }
        public string[] SortOrder { get; set; } = [];
        public string Search { get; set; } = string.Empty;
        public string[] Items { get; set; } = [];
        public Dictionary<string, Dictionary<string, HighlightRange[]>>? Highlights { get; set; }
    }

    [Fact]
    public void marks_each_range()
    {
        Assert.Equal("[Jo]hn [Jo]nes", Render("John Jones", new(0, 2), new(5, 2)));
    }

    [Fact]
    public void no_ranges_gives_back_the_text()
    {
        Assert.Equal("Acme", Render("Acme"));
        Assert.Empty(HighlightRange.Segments(null, new[] { new HighlightRange(0, 2) }));
    }

    [Fact]
    public void ranges_are_sorted_and_overlapping_or_touching_ones_merged()
    {
        Assert.Equal("[abcde]f", Render("abcdef", new(3, 2), new(0, 2), new(1, 3)));
        Assert.Equal("[abcd]ef", Render("abcdef", new(0, 2), new(2, 2)));
    }

    [Fact]
    public void ranges_are_clipped_to_a_truncated_preview()
    {
        // The server's ranges are for the whole body; the page shows the first 5 characters.
        Assert.Equal("ab[cde]", Render("abcde", new(2, 10), new(20, 3)));
    }

    [Fact]
    public void highlights_survive_the_web_json_round_trip_with_property_names_intact()
    {
        var list = new HighlightedList
        {
            Items = ["x"],
            Search = "Jo",
            Highlights = new()
            {
                ["c1"] = new() { ["FullName"] = new[] { new HighlightRange(0, 2) } },
            },
        };

        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var json = JsonSerializer.Serialize(list, options);
        var back = JsonSerializer.Deserialize<HighlightedList>(json, options)!;

        // Dictionary keys are not camel-cased, so nameof(Item.Prop) on the client finds them.
        Assert.Contains("\"FullName\"", json);
        var range = Assert.Single(back.Highlights!["c1"]["FullName"]);
        Assert.Equal((0, 2), (range.Start, range.Length));
    }
}
