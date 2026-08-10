// using System.Text.Json.Serialization;

// namespace NtStreamer.SDK.Models.Requests;

// [JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
// [JsonDerivedType(typeof(AddFileSourceRequest), typeDiscriminator: "file")]
// [JsonDerivedType(typeof(AddGeneratorSourceRequest), typeDiscriminator: "generator")]
// public abstract class AddSourceRequest
// {
//     public required string Path { get; set; }
//     public bool Enabled { get; set; } = true;
// }

// public sealed class AddFileSourceRequest : AddSourceRequest
// {
//     public string FilePath { get; set; } = "";
//     public bool Loop { get; set; } = true;
// }

// public sealed class AddGeneratorSourceRequest : AddSourceRequest
// {
//     public int Width { get; set; } = 640;
//     public int Height { get; set; } = 480;
//     public int Fps { get; set; } = 25;
//     public FrameGeneratorType Pattern { get; set; } = FrameGeneratorType.Box;
// }

// public enum FrameGeneratorType
// {
//     Box = 0,
//     TvTest = 1,
//     MovingBall = 2,
// }
