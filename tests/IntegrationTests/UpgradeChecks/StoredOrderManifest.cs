#nullable enable

using System.Collections.Generic;

namespace Microsoft.eShopWeb.IntegrationTests.UpgradeChecks;

// The .NET 6 writer links this file, so the record shapes it serializes and the shapes the
// .NET 10 reader deserializes come from one definition. Keep it within C# 10.

/// <summary>What the .NET 6 writer saved, as it recorded it after SaveChanges assigned the Ids.</summary>
public sealed record StoredOrderManifest(string WriterRuntime, string EfCoreVersion, IReadOnlyList<RecordedOrder> Orders);

/// <summary>A saved order; <see cref="BuyerId"/> is the buyer the writer saved it for, which the buyer read path queries by.</summary>
public sealed record RecordedOrder(int OrderId, string BuyerId, int LineCount, IReadOnlyList<RecordedLine> Lines);

public sealed record RecordedLine(int OrderItemId, int CatalogItemId, string ProductName, string? PictureUri);

/// <summary>An order as the .NET 10 reader loaded it.</summary>
public sealed record ReloadedOrder(int OrderId, IReadOnlyList<ReloadedLine> Lines);

/// <summary>A loaded order line; <see cref="ItemOrdered"/> is null when EF Core did not build the owned details.</summary>
public sealed record ReloadedLine(int OrderItemId, ReloadedItemOrdered? ItemOrdered);

public sealed record ReloadedItemOrdered(int CatalogItemId, string ProductName, string? PictureUri);
