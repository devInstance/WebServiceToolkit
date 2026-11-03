using System.Collections.Generic;

namespace DevInstance.WebServiceToolkit.Common.Model;

/// <summary>
/// Optional companion to <see cref="IModelList{T}"/> for list responses that carry search highlights.
/// </summary>
/// <remarks>
/// Kept separate from <see cref="IModelList{T}"/> on purpose: adding a member there would break every
/// implementer. A list class opts in by implementing both interfaces; clients check
/// <c>list is IModelListHighlights</c>.
/// Dictionary keys are serialized as-is (not camel-cased), so a client can look up
/// <c>nameof(Item.Property)</c> directly.
/// </remarks>
public interface IModelListHighlights
{
    /// <summary>
    /// Item id → DTO property name → matched ranges in that property's value.
    /// Null when the list was not searched.
    /// </summary>
    Dictionary<string, Dictionary<string, HighlightRange[]>>? Highlights { get; set; }
}
