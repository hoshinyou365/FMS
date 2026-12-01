using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FMS.Models.Migrations
{
    /// <inheritdoc />
    public partial class AutomaticProjectContracts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ProjectContracts",
                columns: table => new
                {
                    ProjectContractId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    JobRequestId = table.Column<int>(type: "int", nullable: false),
                    JobProposalId = table.Column<int>(type: "int", nullable: false),
                    ClientId = table.Column<int>(type: "int", nullable: false),
                    FreelancerId = table.Column<int>(type: "int", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    ParentContractId = table.Column<int>(type: "int", nullable: true),
                    ClientFullName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ClientEmail = table.Column<string>(type: "nvarchar(254)", maxLength: 254, nullable: false),
                    FreelancerFullName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    FreelancerEmail = table.Column<string>(type: "nvarchar(254)", maxLength: 254, nullable: false),
                    ProjectTitle = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ProjectDescription = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    ScopeOfWork = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    ExpectedDeliverables = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Requirements = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    FreelancerProposal = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    AgreedAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    PaymentMethod = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    PaymentTerms = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    PaymentSchedule = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    StartDateUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ExpectedCompletionDateUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    DeadlineUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ClientResponsibilities = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    FreelancerResponsibilities = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    TermsAndConditions = table.Column<string>(type: "nvarchar(max)", maxLength: 5000, nullable: false),
                    Addendum = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    ContractStatus = table.Column<int>(type: "int", nullable: false),
                    ClientAcceptedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    FreelancerAcceptedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RevisionRequestedById = table.Column<int>(type: "int", nullable: true),
                    RevisionRequest = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProjectContracts", x => x.ProjectContractId);
                    table.CheckConstraint("CK_ProjectContracts_Accepted", "[ContractStatus] NOT IN (4, 7) OR ([ClientAcceptedAtUtc] IS NOT NULL AND [FreelancerAcceptedAtUtc] IS NOT NULL)");
                    table.CheckConstraint("CK_ProjectContracts_Amount", "[AgreedAmount] > 0");
                    table.CheckConstraint("CK_ProjectContracts_Status", "[ContractStatus] BETWEEN 1 AND 7");
                    table.CheckConstraint("CK_ProjectContracts_Version", "[Version] > 0");
                    table.ForeignKey(
                        name: "FK_ProjectContracts_CustomerProfiles_ClientId",
                        column: x => x.ClientId,
                        principalTable: "CustomerProfiles",
                        principalColumn: "CustomerId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProjectContracts_FreelancerProfiles_FreelancerId",
                        column: x => x.FreelancerId,
                        principalTable: "FreelancerProfiles",
                        principalColumn: "FreelancerId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProjectContracts_JobProposals_JobProposalId",
                        column: x => x.JobProposalId,
                        principalTable: "JobProposals",
                        principalColumn: "JobProposalId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProjectContracts_JobRequests_JobRequestId",
                        column: x => x.JobRequestId,
                        principalTable: "JobRequests",
                        principalColumn: "JobRequestId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProjectContracts_ProjectContracts_ParentContractId",
                        column: x => x.ParentContractId,
                        principalTable: "ProjectContracts",
                        principalColumn: "ProjectContractId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProjectContracts_Users_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProjectContracts_Users_RevisionRequestedById",
                        column: x => x.RevisionRequestedById,
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectContracts_ClientId",
                table: "ProjectContracts",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectContracts_CreatedByUserId",
                table: "ProjectContracts",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectContracts_FreelancerId",
                table: "ProjectContracts",
                column: "FreelancerId");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectContracts_JobProposalId",
                table: "ProjectContracts",
                column: "JobProposalId");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectContracts_JobRequestId_Version",
                table: "ProjectContracts",
                columns: new[] { "JobRequestId", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProjectContracts_ParentContractId",
                table: "ProjectContracts",
                column: "ParentContractId");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectContracts_RevisionRequestedById",
                table: "ProjectContracts",
                column: "RevisionRequestedById");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [ProjectContracts]
                    WHERE [ClientAcceptedAtUtc] IS NOT NULL AND [FreelancerAcceptedAtUtc] IS NOT NULL)
                    THROW 51002, 'Accepted project contract evidence cannot be removed by rolling back this migration.', 1;
                """);

            migrationBuilder.DropTable(
                name: "ProjectContracts");
        }
    }
}
