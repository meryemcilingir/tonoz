using Npgsql;

namespace HospitalityOS.IntegrationTests;

/// <summary>B's dining resources for the tenant isolation suite (task 3.4), as raw SQL under <c>hos_app</c>.</summary>
public sealed record SeededDining(Guid OutletId, Guid SectionId, Guid StockItemId, Guid MenuItemId, Guid OrderId, Guid TicketId);

public static class DiningSeed
{
    /// <summary>An outlet with one section, a stocked item ("Seeded dish of tenant B") and a placed order of the stay with its ticket.</summary>
    public static async Task<SeededDining> SeedDiningAsync(this PostgresFixture database, SeededHotel hotel, Guid roomId, Guid stayId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(hotel);
        var seeded = new SeededDining(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await HotelSeed.ExecuteAsync(connection, transaction, "SELECT set_config('app.tenant_id', @tenant_id::text, true)", cancellationToken, ("tenant_id", hotel.Tenant.TenantId.Value));
        await HotelSeed.ExecuteAsync(
            connection,
            transaction,
            """
            INSERT INTO dining.outlets (id, tenant_id, property_id, code, name, accept_timeout_minutes, is_active)
            VALUES (@outlet, @tenant_id, @property_id, 'ROOM-SERVICE', '{"en": "Seeded outlet of tenant B"}', 15, true);
            INSERT INTO dining.menu_sections (id, tenant_id, outlet_id, name, sort_order) VALUES (@section, @tenant_id, @outlet, '{"en": "Mains"}', 1);
            INSERT INTO dining.stock_items (id, tenant_id, property_id, name, unit, quantity_on_hand, low_threshold, low_signalled)
            VALUES (@stock, @tenant_id, @property_id, 'Seeded stock of tenant B', 'portion', 10, 2, false);
            INSERT INTO dining.menu_items (id, tenant_id, outlet_id, section_id, name, description, price_amount, price_currency, allergens, is_available, stock_item_id, station, sort_order)
            VALUES (@item, @tenant_id, @outlet, @section, '{"en": "Seeded dish of tenant B"}', '{}', 12, 'EUR', '{Milk}', true, @stock, 'Kitchen', 1);
            INSERT INTO dining.orders (id, tenant_id, property_id, outlet_id, stay_id, room_id, room_number, reservation_id, status, channel, total_amount, total_currency,
                business_date, language, notes, allergy_snapshot, allergy_snapshot_cleared_at, charge_to_room, source_request_id, placed_by, placed_at, accepted_at,
                preparing_at, ready_at, picked_up_at, delivered_at, closed_at, end_reason, unbilled_loss)
            VALUES (@order, @tenant_id, @property_id, @outlet, @stay, @room, '101', NULL, 'Placed', 'GuestApp', 12, 'EUR', CURRENT_DATE, 'en', NULL,
                '{"allergies": [{"allergen": "Milk", "text": "Seeded allergy of tenant B"}], "dietary": []}', NULL, true, NULL, NULL, now(), NULL, NULL, NULL, NULL, NULL, NULL, NULL, false);
            INSERT INTO dining.order_lines (id, tenant_id, order_id, line_number, menu_item_id, name, unit_price_amount, unit_price_currency, quantity, notes, station, allergens, stock_item_id)
            VALUES (gen_random_uuid(), @tenant_id, @order, 1, @item, 'Seeded dish of tenant B', 12, 'EUR', 1, NULL, 'Kitchen', '{Milk}', @stock);
            INSERT INTO dining.kitchen_tickets (id, tenant_id, property_id, order_id, station, status, started_at, ready_at)
            VALUES (@ticket, @tenant_id, @property_id, @order, 'Kitchen', 'New', NULL, NULL);
            """,
            cancellationToken,
            ("outlet", seeded.OutletId),
            ("section", seeded.SectionId),
            ("stock", seeded.StockItemId),
            ("item", seeded.MenuItemId),
            ("order", seeded.OrderId),
            ("ticket", seeded.TicketId),
            ("room", roomId),
            ("stay", stayId),
            ("tenant_id", hotel.Tenant.TenantId.Value),
            ("property_id", hotel.Tenant.PropertyId.Value));
        await transaction.CommitAsync(cancellationToken);
        return seeded;
    }
}
