using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using LinqToDB;
using LinqToDB.Data;
using LinqToDB.Mapping;

namespace NtStreamer.Infrastructure.Persistence;

public sealed class MediaIndexDbContext : DataConnection
{
    private static readonly MappingSchema _mappingSchema = BuildMappingSchema();
    public ITable<FileRecord> Files => this.GetTable<FileRecord>();
    public ITable<FileThumbnailRecord> Thumbnails => this.GetTable<FileThumbnailRecord>();

    public MediaIndexDbContext(DataOptions<MediaIndexDbContext> options)
        : base(WithMappingSchema(options.Options, _mappingSchema))
    {
    }

    private static DataOptions WithMappingSchema(DataOptions options, MappingSchema mappingSchema)
    {
        return options.UseMappingSchema(mappingSchema);
    }

    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(FileRecord))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(FileThumbnailRecord))]
    private static MappingSchema BuildMappingSchema()
    {
        var schema = new MappingSchema();
        schema.SetConverter<DateOnly, string>(date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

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

        builder.Entity<FileThumbnailRecord>()
            .HasTableName("file_thumbnails")
            .HasPrimaryKey(x => x.FileId)
            .Property(x => x.FileId)
                .HasColumnName("file_id")
                .IsNullable(false)
            .Property(x => x.Content)
                .HasColumnName("content")
                .IsNullable(false)
            .Property(x => x.ContentType)
                .HasColumnName("content_type")
                .HasLength(100)
                .IsNullable(false)
            .Property(x => x.CreatedAt)
                .HasColumnName("created_at")
                .IsNullable(false);

        builder.Build();
        return schema;
    }
}
