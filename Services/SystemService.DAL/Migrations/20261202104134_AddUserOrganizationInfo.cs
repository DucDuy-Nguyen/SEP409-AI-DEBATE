using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SystemService.DAL.Migrations
{
    /// <inheritdoc />
    public partial class AddUserOrganizationInfo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
IF COL_LENGTH('Users', 'OrganizationName') IS NULL
    ALTER TABLE [Users] ADD [OrganizationName] nvarchar(200) NULL;
IF COL_LENGTH('Users', 'OrganizationType') IS NULL
    ALTER TABLE [Users] ADD [OrganizationType] nvarchar(50) NULL;
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
IF COL_LENGTH('Users', 'OrganizationName') IS NOT NULL
    ALTER TABLE [Users] DROP COLUMN [OrganizationName];
IF COL_LENGTH('Users', 'OrganizationType') IS NOT NULL
    ALTER TABLE [Users] DROP COLUMN [OrganizationType];
");
        }
    }
}
