using System.Diagnostics.CodeAnalysis;
using LinqToDB;
using LinqToDB.Data;
using LinqToDB.Mapping;

namespace NtStreamer.Infrastructure.Persistence;

public sealed class MediaIndexDbContext : DataConnection
{
    internal static readonly MappingSchema _mappingSchema = BuildMappingSchema();
    public ITable<FileRecord> Files => this.GetTable<FileRecord>();

    public MediaIndexDbContext(DataOptions<MediaIndexDbContext> options)
        : base(WithMappingSchema(options.Options, _mappingSchema))
    {
    }

    private static DataOptions WithMappingSchema(DataOptions options, MappingSchema mappingSchema)
    {
        return options.UseMappingSchema(mappingSchema);
    }

    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(FileRecord))]
    private static MappingSchema BuildMappingSchema()
    {
        var schema = new MappingSchema();
        var builder = new FluentMappingBuilder(schema);

        builder.Entity<FileRecord>()
            .HasTableName("files")
            .HasPrimaryKey(x => x.Id)
            .Property(x => x.Filename)
                .HasColumnName("filename")
                .HasLength(500)
                .IsNullable(false)
            .Property(x => x.MimeType)
                .HasColumnName("mime_type")
                .HasLength(500)
                .IsNullable(false)
            .Property(x => x.Length)
                .HasColumnName("length")
                .IsNullable(false)
            .Property(x => x.UploadDate)
                .HasColumnName("upload_date")
                .IsNullable(false)
            .Property(x => x.Sha256)
                .HasColumnName("sha256")
                .HasLength(64)
                .IsNullable(false)
            .Property(x => x.MetadataJson)
                .HasColumnName("metadata_json")
                .HasLength(3000)
                .IsNullable(false);

        builder.Build();
        return schema;
    }
}