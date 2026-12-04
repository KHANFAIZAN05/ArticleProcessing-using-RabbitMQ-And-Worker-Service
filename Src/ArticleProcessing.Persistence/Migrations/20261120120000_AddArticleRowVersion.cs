using ArticleProcessing.Persistence.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace ArticleProcessing.Persistence.Migrations;

[DbContext(typeof(ArticleDbContext))]
[Migration("20261120120000_AddArticleRowVersion")]
public partial class AddArticleRowVersion : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.AddColumn<byte[]>(
        name: "RowVersion", table: "Articles", type: "rowversion", rowVersion: true, nullable: false);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropColumn(name: "RowVersion", table: "Articles");

    protected override void BuildTargetModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasAnnotation("ProductVersion", "10.0.15")
            .HasAnnotation("Relational:MaxIdentifierLength", 128);
        modelBuilder.UseIdentityColumns();

        modelBuilder.Entity("ArticleProcessing.Models.Article", article =>
        {
            article.Property<Guid>("Id").ValueGeneratedOnAdd().HasColumnType("uniqueidentifier");
            article.Property<string>("Body").IsRequired().HasColumnType("nvarchar(max)");
            article.Property<DateTime>("CreatedOn").HasColumnType("datetime2");
            article.Property<DateTime?>("ProcessedOn").HasColumnType("datetime2");
            article.Property<byte[]>("RowVersion").IsRequired().IsRowVersion().HasColumnType("rowversion");
            article.Property<int>("Status").HasColumnType("int");
            article.Property<string>("Title").IsRequired().HasColumnType("nvarchar(max)");
            article.HasKey("Id");
            article.ToTable("Articles");
        });
    }
}