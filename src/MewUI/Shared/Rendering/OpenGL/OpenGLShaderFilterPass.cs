using System.Runtime.CompilerServices;
using System.Text;

using Aprillz.MewUI.Native;
using Aprillz.MewUI.Rendering.Filters;

namespace Aprillz.MewUI.Rendering.OpenGL;

/// <summary>
/// Runs the GLSL fragment module of a <see cref="ShaderFilter"/> program over its inputs into a target the size of
/// the first. The pass supplies the vertex stage, which hands the fragment stage <c>mew_position</c> in output pixels
/// from the top-left; the fragment stage reads <c>mew_input0</c> to <c>mew_input3</c> and the constant block <c>mew_constants</c>.
/// </summary>
internal static unsafe class OpenGLShaderFilterPass
{
    private static readonly ShaderModuleFormat[] _acceptedFormats = [ShaderModuleFormat.GlslSource];

    // Programs are kept per filter program for the process, as the other filter passes keep theirs: MewUI's GL
    // contexts share one object namespace.
    private static readonly ConditionalWeakTable<ShaderFilterProgram, ProgramEntry> _programs = new();
    private static readonly object _lock = new();

    // GLSL 1.40 like the other filter passes. The target's rows run bottom-up, so the top of the image is at y = 1.
    private const string VERTEX_SHADER_SOURCE = @"#version 140
in vec2 a_pos;
out vec2 mew_position;
uniform vec2 mew_target_size;
void main() {
    mew_position = vec2(a_pos.x * 0.5 + 0.5, 0.5 - a_pos.y * 0.5) * mew_target_size;
    gl_Position = vec4(a_pos, 0.0, 1.0);
}";

    // Constant blocks up to this many floats go on the stack.
    private const int STACK_CONSTANT_LIMIT = 256;

    private sealed class ProgramEntry
    {
        public uint Program;
        public readonly int[] InputLocations = [-1, -1, -1, -1];
        public int ConstantsLocation = -1;
        public int TargetSizeLocation = -1;
        public bool Failed;
    }

    /// <summary>
    /// Draws <paramref name="filter"/> from <paramref name="sources"/>, one per input, into <paramref name="dest"/>;
    /// false when the program has no GLSL module, it does not compile, or the context cannot run it.
    /// </summary>
    public static bool TryRun(ShaderFilter filter, IImageFilterContext context, ReadOnlySpan<FilterResult> inputs,
        ReadOnlySpan<OpenGLPixelRenderSurface> sources, OpenGLPixelRenderSurface dest)
    {
        if (dest.Fbo == 0 || !OpenGLExt.IsShaderPipelineSupported)
        {
            return false;
        }

        foreach (var source in sources)
        {
            if (source.Texture == 0)
            {
                return false;
            }
        }

        var entry = GetProgram(filter.Program);
        if (entry == null)
        {
            return false;
        }

        uint vertexArray = OpenGLFilterPasses.GetQuadVertexArray();
        if (vertexArray == 0)
        {
            return false;
        }

        int count = filter.ConstantCount;
        Span<float> constants = count <= STACK_CONSTANT_LIMIT ? stackalloc float[count] : new float[count];
        filter.WriteConstants(constants, context, inputs, ShaderTextureCoordinates.BottomUp);

        int prevFbo = GL.GetInteger(OpenGLExt.GL_FRAMEBUFFER_BINDING);

        OpenGLExt.UseProgram(entry.Program);
        OpenGLExt.BindVertexArray(vertexArray);
        for (int index = 0; index < sources.Length; index++)
        {
            OpenGLExt.ActiveTexture(OpenGLExt.GL_TEXTURE0 + (uint)index);
            GL.BindTexture(GL.GL_TEXTURE_2D, sources[index].Texture);
            GL.TexParameteri(GL.GL_TEXTURE_2D, GL.GL_TEXTURE_MIN_FILTER, (int)GL.GL_LINEAR);
            GL.TexParameteri(GL.GL_TEXTURE_2D, GL.GL_TEXTURE_MAG_FILTER, (int)GL.GL_LINEAR);
            GL.TexParameteri(GL.GL_TEXTURE_2D, GL.GL_TEXTURE_WRAP_S, (int)GL.GL_CLAMP_TO_EDGE);
            GL.TexParameteri(GL.GL_TEXTURE_2D, GL.GL_TEXTURE_WRAP_T, (int)GL.GL_CLAMP_TO_EDGE);
            if (entry.InputLocations[index] >= 0)
            {
                OpenGLExt.Uniform1i(entry.InputLocations[index], index);
            }
        }
        if (entry.TargetSizeLocation >= 0)
        {
            OpenGLExt.Uniform2f(entry.TargetSizeLocation, dest.PixelWidth, dest.PixelHeight);
        }
        if (entry.ConstantsLocation >= 0)
        {
            OpenGLExt.Uniform4fv(entry.ConstantsLocation, constants);
        }

        OpenGLExt.BindFramebuffer(OpenGLExt.GL_FRAMEBUFFER, dest.Fbo);
        GL.Viewport(0, 0, dest.PixelWidth, dest.PixelHeight);
        GL.Disable(GL.GL_BLEND);
        GL.ClearColor(0f, 0f, 0f, 0f);
        GL.Clear(GL.GL_COLOR_BUFFER_BIT);
        OpenGLExt.DrawArrays(OpenGLExt.GL_TRIANGLE_STRIP, 0, 4);

        // The other filter passes bind unit 0 without selecting it.
        for (int index = sources.Length - 1; index > 0; index--)
        {
            OpenGLExt.ActiveTexture(OpenGLExt.GL_TEXTURE0 + (uint)index);
            GL.BindTexture(GL.GL_TEXTURE_2D, 0);
        }
        OpenGLExt.ActiveTexture(OpenGLExt.GL_TEXTURE0);
        OpenGLExt.BindVertexArray(0);
        OpenGLExt.UseProgram(0);
        OpenGLExt.BindFramebuffer(OpenGLExt.GL_FRAMEBUFFER, (uint)prevFbo);

        // Deferred like the other filter passes: reading back per node would stall the GPU once per filter.
        dest.RequestDeferredReadback();
        dest.IncrementVersion();
        return true;
    }

    private static ProgramEntry? GetProgram(ShaderFilterProgram program)
    {
        lock (_lock)
        {
            if (_programs.TryGetValue(program, out var existing))
            {
                return existing.Failed ? null : existing;
            }

            var entry = new ProgramEntry();
            _programs.Add(program, entry);
            var module = program.FindModule(_acceptedFormats);
            if (module == null || !TryBuild(module.Value, entry))
            {
                entry.Failed = true;
                return null;
            }

            return entry;
        }
    }

    private static bool TryBuild(ShaderModuleDescriptor module, ProgramEntry entry)
    {
        string name = module.DebugName ?? "shader filter";
        uint vertexShader = Compile(OpenGLExt.GL_VERTEX_SHADER, VERTEX_SHADER_SOURCE, "shader filter vertex stage");
        if (vertexShader == 0)
        {
            return false;
        }

        uint fragmentShader = Compile(OpenGLExt.GL_FRAGMENT_SHADER, Encoding.UTF8.GetString(module.Data.Span), name);
        if (fragmentShader == 0)
        {
            OpenGLExt.DeleteShader(vertexShader);
            return false;
        }

        uint program = OpenGLExt.CreateProgram();
        if (program == 0)
        {
            OpenGLExt.DeleteShader(vertexShader);
            OpenGLExt.DeleteShader(fragmentShader);
            return false;
        }

        OpenGLExt.AttachShader(program, vertexShader);
        OpenGLExt.AttachShader(program, fragmentShader);
        OpenGLExt.LinkProgram(program);
        OpenGLExt.DeleteShader(vertexShader);
        OpenGLExt.DeleteShader(fragmentShader);
        if (OpenGLExt.GetProgramiv(program, OpenGLExt.GL_LINK_STATUS) == 0)
        {
            System.Diagnostics.Debug.WriteLine($"[ShaderFilter] {name} failed to link: {OpenGLExt.GetProgramInfoLog(program)}");
            OpenGLExt.DeleteProgram(program);
            return false;
        }

        entry.Program = program;
        for (int index = 0; index < entry.InputLocations.Length; index++)
        {
            entry.InputLocations[index] = OpenGLExt.GetUniformLocation(program, "mew_input" + index);
        }
        entry.ConstantsLocation = OpenGLExt.GetUniformLocation(program, "mew_constants");
        entry.TargetSizeLocation = OpenGLExt.GetUniformLocation(program, "mew_target_size");
        return true;
    }

    private static uint Compile(uint type, string source, string name)
    {
        uint shader = OpenGLExt.CreateShader(type);
        if (shader == 0)
        {
            return 0;
        }

        OpenGLExt.ShaderSource(shader, source);
        OpenGLExt.CompileShader(shader);
        if (OpenGLExt.GetShaderiv(shader, OpenGLExt.GL_COMPILE_STATUS) == 0)
        {
            System.Diagnostics.Debug.WriteLine($"[ShaderFilter] {name} failed to compile: {OpenGLExt.GetShaderInfoLog(shader)}");
            OpenGLExt.DeleteShader(shader);
            return 0;
        }

        return shader;
    }
}
