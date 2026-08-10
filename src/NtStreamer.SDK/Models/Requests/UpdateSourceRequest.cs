// using System.Text.Json.Serialization;

// namespace NtStreamer.SDK.Models.Requests;

// [JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
// [JsonDerivedType(typeof(UpdateFileSourceRequest), typeDiscriminator: "file")]
// [JsonDerivedType(typeof(UpdateGeneratorSourceRequest), typeDiscriminator: "generator")]
// public abstract class UpdateSourceRequest
// {
//     public required string Path { get; set; }
//     public bool Enabled { get; set; } = true;
// }

// public sealed class UpdateFileSourceRequest : UpdateSourceRequest
// {
//     public string FilePath { get; set; } = "";
//     public bool Loop { get; set; } = true;
// }

// public sealed class UpdateGeneratorSourceRequest : UpdateSourceRequest
// {
//     public int Width { get; set; } = 640;
//     public int Height { get; set; } = 480;
//     public int Fps { get; set; } = 25;
//     public FrameGeneratorType Pattern { get; set; } = FrameGeneratorType.Box;
// }
