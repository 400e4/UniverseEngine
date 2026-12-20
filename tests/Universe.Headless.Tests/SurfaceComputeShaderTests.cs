using System.Text;
using Silk.NET.Shaderc;

namespace Universe.Headless.Tests;

public sealed unsafe class SurfaceComputeShaderTests
{
    [Fact]
    public void TerrainVertexShaderCompilesWithCanonicalSurfaceKernel()
    {
        string source = File.ReadAllText("overview.vert").Replace("#include \"surface_field.glsl\"",
            File.ReadAllText("surface_field.glsl"), StringComparison.Ordinal);
        using var shaderc = Shaderc.GetApi();
        Compiler* compiler = shaderc.CompilerInitialize();
        Assert.NotEqual((nint)0, (nint)compiler);
        try
        {
            CompilationResult* result = shaderc.CompileIntoSpv(compiler, source,
                (nuint)Encoding.UTF8.GetByteCount(source), ShaderKind.VertexShader,
                "overview.vert", "main", null);
            Assert.NotEqual((nint)0, (nint)result);
            try
            {
                Assert.True(shaderc.ResultGetCompilationStatus(result) == CompilationStatus.Success,
                    shaderc.ResultGetErrorMessageS(result));
                Assert.True(shaderc.ResultGetLength(result) >= 20);
            }
            finally { shaderc.ResultRelease(result); }
        }
        finally { shaderc.CompilerRelease(compiler); }
    }

    [Fact]
    public void SurfaceQueryShaderCompilesToSpirvWithoutGpu()
    {
        string source = File.ReadAllText("surface_query.comp").Replace("#include \"surface_field.glsl\"", File.ReadAllText("surface_field.glsl"), StringComparison.Ordinal);
        using var shaderc = Shaderc.GetApi();
        Compiler* compiler = shaderc.CompilerInitialize();
        Assert.NotEqual((nint)0, (nint)compiler);
        try
        {
            CompilationResult* result = shaderc.CompileIntoSpv(compiler, source,
                (nuint)Encoding.UTF8.GetByteCount(source), ShaderKind.ComputeShader,
                "surface_query.comp", "main", null);
            Assert.NotEqual((nint)0, (nint)result);
            try
            {
                Assert.Equal(CompilationStatus.Success, shaderc.ResultGetCompilationStatus(result));
                Assert.True(shaderc.ResultGetLength(result) >= 20);
                uint* words = (uint*)shaderc.ResultGetBytes(result);
                Assert.Equal(0x07230203u, words[0]);
            }
            finally { shaderc.ResultRelease(result); }
        }
        finally { shaderc.CompilerRelease(compiler); }
    }
}
