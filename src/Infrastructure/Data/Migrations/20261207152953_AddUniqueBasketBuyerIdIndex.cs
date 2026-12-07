using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Microsoft.eShopWeb.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddUniqueBasketBuyerIdIndex : Migration
    {
        /// <summary>
        /// Merges each buyer's duplicate baskets into that buyer's lowest-Id basket, so the unique
        /// index on BuyerId can be created on a database that already holds duplicates.
        /// The statements run in order and use only SQL that SQL Server and SQLite both accept,
        /// so tests can run the same text on SQLite.
        /// </summary>
        /// <remarks>
        /// Item lines are moved unchanged, never combined or repriced, so no quantity or price is lost.
        /// Only extra baskets left with no lines are deleted: a line that another app instance adds to an
        /// extra basket while this runs keeps its basket, the index creation then fails, and the
        /// migration's transaction rolls back with every row in place.
        /// </remarks>
        public static readonly string[] MergeDuplicateBasketsSql =
        {
            @"UPDATE BasketItems
SET BasketId = (
    SELECT MIN(survivor.Id)
    FROM Baskets survivor
    WHERE survivor.BuyerId = (SELECT owner.BuyerId FROM Baskets owner WHERE owner.Id = BasketItems.BasketId))
WHERE EXISTS (
    SELECT 1
    FROM Baskets owner
    JOIN Baskets survivor ON survivor.BuyerId = owner.BuyerId AND survivor.Id < owner.Id
    WHERE owner.Id = BasketItems.BasketId)",

            @"DELETE FROM Baskets
WHERE EXISTS (
    SELECT 1 FROM Baskets survivor
    WHERE survivor.BuyerId = Baskets.BuyerId AND survivor.Id < Baskets.Id)
AND NOT EXISTS (
    SELECT 1 FROM BasketItems item
    WHERE item.BasketId = Baskets.Id)",
        };

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var statement in MergeDuplicateBasketsSql)
            {
                migrationBuilder.Sql(statement);
            }

            migrationBuilder.CreateIndex(
                name: "IX_Baskets_BuyerId",
                table: "Baskets",
                column: "BuyerId",
                unique: true);
        }

        /// <inheritdoc />
        /// <remarks>
        /// Only the index is dropped. Baskets that Up merged stay merged: the original split of
        /// lines between them is not recorded, so it cannot be restored.
        /// </remarks>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Baskets_BuyerId",
                table: "Baskets");
        }
    }
}
