using HospitalityOS.Modules.Platform.Infrastructure;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HospitalityOS.Modules.Platform.Infrastructure.Migrations
{
    /// <summary>
    /// The stay each demo sandbox tenant keeps for the demo's guest role (ADR-0032 §4, owner 2026-12-26): a platform
    /// registry table beside <c>platform.demo_sandboxes</c> — no rights for <c>hos_app</c>, read and written by
    /// <c>hos_platform</c>, no <c>tenant_id</c> column (it is not tenant data and is never cloned from a template). The row
    /// goes with its tenant (<c>platform.delete_demo_tenant</c> deletes the tenant; the foreign key cascades). SQL only, as
    /// the other registry tables: the model snapshot does not change.
    /// </summary>
    [DbContext(typeof(PlatformDbContext))]
    [Migration("20261226200000_DemoGuestStays")]
    internal sealed class DemoGuestStays : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                CREATE TABLE platform.demo_guest_stays (
                    demo_tenant_id uuid NOT NULL,
                    stay_id uuid NOT NULL,
                    pinned_at timestamp with time zone NOT NULL,
                    CONSTRAINT pk_demo_guest_stays PRIMARY KEY (demo_tenant_id),
                    CONSTRAINT fk_demo_guest_stays_tenants FOREIGN KEY (demo_tenant_id) REFERENCES platform.tenants (id) ON DELETE CASCADE
                );

                REVOKE ALL ON platform.demo_guest_stays FROM hos_app;
                GRANT SELECT, INSERT, UPDATE ON platform.demo_guest_stays TO hos_platform;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TABLE IF EXISTS platform.demo_guest_stays;");
        }
    }
}
