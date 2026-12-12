using System;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SRAUMOAR.Modelos;

#nullable disable

namespace SRAUMOAR.Migrations;

[DbContext(typeof(Contexto))]
[Migration("20261211183000_AgregarNumeracionFiscalDte")]
public partial class AgregarNumeracionFiscalDte : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "EjercicioInicioNumeracionControl",
            table: "ConfiguracionFacturacionElectronica",
            type: "int",
            nullable: false,
            defaultValue: 2027);

        migrationBuilder.AddColumn<string>(
            name: "ModoNumeracionControl",
            table: "ConfiguracionFacturacionElectronica",
            type: "nvarchar(20)",
            maxLength: 20,
            nullable: false,
            defaultValue: "ESTABLECIMIENTO");

        migrationBuilder.CreateTable(
            name: "DteNumeradoresFiscales",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                AmbienteFiscal = table.Column<string>(type: "nvarchar(2)", maxLength: 2, nullable: false),
                EjercicioFiscal = table.Column<int>(type: "int", nullable: false),
                Alcance = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                Establecimiento = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                UltimoNumero = table.Column<long>(type: "bigint", nullable: false),
                UltimaActualizacion = table.Column<DateTime>(type: "datetime2", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DteNumeradoresFiscales", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_DteNumeradoresFiscales_AmbienteFiscal_EjercicioFiscal_Alcance_Establecimiento",
            table: "DteNumeradoresFiscales",
            columns: new[] { "AmbienteFiscal", "EjercicioFiscal", "Alcance", "Establecimiento" },
            unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "DteNumeradoresFiscales");
        migrationBuilder.DropColumn(name: "EjercicioInicioNumeracionControl", table: "ConfiguracionFacturacionElectronica");
        migrationBuilder.DropColumn(name: "ModoNumeracionControl", table: "ConfiguracionFacturacionElectronica");
    }
}
