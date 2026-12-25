using HospitalityOS.Modules.Dining.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HospitalityOS.Modules.Dining.Infrastructure.Configurations;


internal sealed class OutletConfiguration : IEntityTypeConfiguration<Outlet>
{
    public void Configure(EntityTypeBuilder<Outlet> builder)
    {
        builder.ToTable("outlets", table => table.HasCheckConstraint("ck_outlets_accept_timeout", "accept_timeout_minutes BETWEEN 1 AND 240"));
        builder.HasKey(outlet => outlet.Id);
        builder.Property(outlet => outlet.Id).ValueGeneratedNever();
        builder.Property(outlet => outlet.Code).HasMaxLength(32);
        builder.Property(outlet => outlet.Name).HasColumnType("jsonb");
        builder.HasIndex(outlet => new { outlet.TenantId, outlet.PropertyId, outlet.Code }).IsUnique();
    }
}

internal sealed class MenuSectionConfiguration : IEntityTypeConfiguration<MenuSection>
{
    public void Configure(EntityTypeBuilder<MenuSection> builder)
    {
        builder.ToTable("menu_sections");
        builder.HasKey(section => section.Id);
        builder.Property(section => section.Id).ValueGeneratedNever();
        builder.Property(section => section.Name).HasColumnType("jsonb");
        builder.HasOne<Outlet>().WithMany().HasForeignKey(section => section.OutletId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(section => new { section.TenantId, section.OutletId });
    }
}

internal sealed class MenuItemConfiguration : IEntityTypeConfiguration<MenuItem>
{
    public void Configure(EntityTypeBuilder<MenuItem> builder)
    {
        builder.ToTable("menu_items", table => table.HasCheckConstraint("ck_menu_items_price", "price_amount >= 0"));
        builder.HasKey(item => item.Id);
        builder.Property(item => item.Id).ValueGeneratedNever();
        builder.Property(item => item.Name).HasColumnType("jsonb");
        builder.Property(item => item.Description).HasColumnType("jsonb");
        builder.Property(item => item.Allergens).HasColumnType("text[]");
        builder.Property(item => item.Station).HasConversion<string>().HasMaxLength(16);
        builder.Property(item => item.RowVersion).IsRowVersion();
        builder.ComplexProperty(item => item.Price, money =>
        {
            money.Property(value => value.Amount).HasColumnName("price_amount").HasColumnType("numeric(19,4)");
            money.Property(value => value.Currency).HasColumnName("price_currency").HasColumnType("char(3)");
        });
        builder.HasOne<Outlet>().WithMany().HasForeignKey(item => item.OutletId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<MenuSection>().WithMany().HasForeignKey(item => item.SectionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StockItem>().WithMany().HasForeignKey(item => item.StockItemId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(item => new { item.TenantId, item.OutletId });
    }
}

internal sealed class StockItemConfiguration : IEntityTypeConfiguration<StockItem>
{
    public void Configure(EntityTypeBuilder<StockItem> builder)
    {
        // D2 / ADR-0027: stock never goes negative — the database refuses it whatever the code does.
        builder.ToTable("stock_items", table =>
        {
            table.HasCheckConstraint("ck_stock_items_quantity", "quantity_on_hand >= 0");
            table.HasCheckConstraint("ck_stock_items_threshold", "low_threshold >= 0");
        });
        builder.HasKey(stock => stock.Id);
        builder.Property(stock => stock.Id).ValueGeneratedNever();
        builder.Property(stock => stock.Name).HasMaxLength(120);
        builder.Property(stock => stock.Unit).HasMaxLength(16);
        builder.HasIndex(stock => new { stock.TenantId, stock.PropertyId });
    }
}

internal sealed class OrderConfiguration : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> builder)
    {
        builder.ToTable("orders", table => table.HasCheckConstraint("ck_orders_total", "total_amount >= 0"));
        builder.HasKey(order => order.Id);
        builder.Property(order => order.Id).ValueGeneratedNever();
        builder.Property(order => order.Status).HasConversion<string>().HasMaxLength(16);
        builder.Property(order => order.Channel).HasConversion<string>().HasMaxLength(16);
        builder.Property(order => order.EndReason).HasConversion<string>().HasMaxLength(16);
        builder.Property(order => order.RoomNumber).HasMaxLength(16);
        builder.Property(order => order.Language).HasMaxLength(8);
        builder.Property(order => order.Notes).HasMaxLength(Order.NotesMaxLength);
        builder.Property(order => order.EndNote).HasMaxLength(200);
        builder.Property(order => order.AllergySnapshot).HasColumnType("jsonb");
        builder.Property(order => order.RowVersion).IsRowVersion();
        builder.Ignore(order => order.IsOpen);
        builder.Ignore(order => order.ReturnsStock);
        builder.ComplexProperty(order => order.Total, money =>
        {
            money.Property(value => value.Amount).HasColumnName("total_amount").HasColumnType("numeric(19,4)");
            money.Property(value => value.Currency).HasColumnName("total_currency").HasColumnType("char(3)");
        });
        builder.HasOne<Outlet>().WithMany().HasForeignKey(order => order.OutletId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(order => new { order.TenantId, order.PropertyId, order.Status, order.PlacedAt });
        builder.HasIndex(order => new { order.TenantId, order.StayId });
        builder.HasIndex(order => new { order.TenantId, order.ReservationId });
    }
}

internal sealed class OrderLineConfiguration : IEntityTypeConfiguration<OrderLine>
{
    public void Configure(EntityTypeBuilder<OrderLine> builder)
    {
        builder.ToTable("order_lines", table => table.HasCheckConstraint("ck_order_lines_quantity", "quantity BETWEEN 1 AND 20"));
        builder.HasKey(line => line.Id);
        builder.Property(line => line.Id).ValueGeneratedNever();
        builder.Property(line => line.Name).HasMaxLength(200);
        builder.Property(line => line.Notes).HasMaxLength(OrderLine.NotesMaxLength);
        builder.Property(line => line.Station).HasConversion<string>().HasMaxLength(16);
        builder.Property(line => line.Allergens).HasColumnType("text[]");
        builder.ComplexProperty(line => line.UnitPrice, money =>
        {
            money.Property(value => value.Amount).HasColumnName("unit_price_amount").HasColumnType("numeric(19,4)");
            money.Property(value => value.Currency).HasColumnName("unit_price_currency").HasColumnType("char(3)");
        });
        builder.HasOne<Order>().WithMany().HasForeignKey(line => line.OrderId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(line => new { line.TenantId, line.OrderId, line.LineNumber }).IsUnique();
    }
}

internal sealed class KitchenTicketConfiguration : IEntityTypeConfiguration<KitchenTicket>
{
    public void Configure(EntityTypeBuilder<KitchenTicket> builder)
    {
        builder.ToTable("kitchen_tickets");
        builder.HasKey(ticket => ticket.Id);
        builder.Property(ticket => ticket.Id).ValueGeneratedNever();
        builder.Property(ticket => ticket.Station).HasConversion<string>().HasMaxLength(16);
        builder.Property(ticket => ticket.Status).HasConversion<string>().HasMaxLength(16);
        builder.Property(ticket => ticket.RowVersion).IsRowVersion();
        builder.HasOne<Order>().WithMany().HasForeignKey(ticket => ticket.OrderId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(ticket => new { ticket.TenantId, ticket.OrderId, ticket.Station }).IsUnique();
        builder.HasIndex(ticket => new { ticket.TenantId, ticket.PropertyId, ticket.Status });
    }
}
