using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MissaoBackend.Migrations
{
    /// <inheritdoc />
    public partial class ReiniciarNumeracaoDasLojasEProdutos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // As lojas e os produtos recomeçam do zero: com as tabelas vazias, a próxima loja
            // e o próximo produto são o n.º 1. Se entretanto existirem registos, o MySQL mantém
            // o contador acima do maior Id em uso. Não altera nem apaga dados.
            migrationBuilder.Sql("ALTER TABLE `Lojas` AUTO_INCREMENT = 1;");
            migrationBuilder.Sql("ALTER TABLE `Produtos` AUTO_INCREMENT = 1;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // O contador anterior não é reposto: não há dados que dependam dele.
        }
    }
}
