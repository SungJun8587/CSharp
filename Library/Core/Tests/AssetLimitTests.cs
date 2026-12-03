using Core.Gfx;
using Xunit;

namespace Core.Tests;

public sealed class AssetLimitTests
{
    [Fact]
    public void OversizedModelFileIsRejected()
    {
        string path = Path.GetTempFileName();
        try
        {
            using (var stream = File.OpenWrite(path)) stream.SetLength(GltfModel.MaxJsonBytes + 1L);
            Assert.Throws<InvalidDataException>(() => GltfModel.Load(path));
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("data:invalid")]
    [InlineData("data:application/octet-stream;base64,!!!")]
    [InlineData("data:application/octet-stream,AAAA")]
    public void InvalidDataUriIsRejected(string uri)
    {
        Assert.Throws<InvalidDataException>(() => GltfModel.Parse(System.Text.Json.JsonSerializer.Serialize(new { buffers = new[] { new { uri } } }), _ => throw new InvalidOperationException()));
    }
}
