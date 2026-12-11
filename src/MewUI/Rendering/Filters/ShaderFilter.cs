namespace Aprillz.MewUI.Rendering.Filters;

/// <summary>
/// A filter shader given as one module per shader format; each backend runs the first module whose format it
/// accepts, and a backend that accepts none of them cannot run the filter.
/// </summary>
/// <remarks>
/// Every module reads the same constant block, in 16-byte vectors: the output size in pixels, the pixels per DIP and
/// the input count; the element's box in output pixels (left, top, right, bottom); its corner radii in pixels (top
/// left, top right, bottom right, bottom left); then for each of four input slots, where the input's pixels start in
/// output pixels with the input's size, and the transform from an input pixel position to its texture coordinate
/// (scale x, scale y, offset x, offset y); then the parameters, four to a vector, the unused tail zero. The output
/// takes the first input's size and place. Positions are pixels from the top-left corner, and colors are
/// premultiplied. Where the filter is not an element's backdrop, the box is the whole output and the radii are zero.
/// </remarks>
public sealed class ShaderFilterProgram
{
    /// <summary>The most inputs a program can read.</summary>
    internal const int MAX_INPUT_COUNT = 4;

    /// <summary>
    /// Creates a program from <paramref name="modules"/>, whose filters each pass <paramref name="parameterCount"/>
    /// values and <paramref name="inputCount"/> inputs.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// <paramref name="modules"/> is empty, <paramref name="parameterCount"/> is negative, or <paramref name="inputCount"/> is not from 1 to 4.
    /// </exception>
    public ShaderFilterProgram(IReadOnlyList<ShaderModuleDescriptor> modules, int parameterCount, int inputCount = 1)
    {
        ArgumentNullException.ThrowIfNull(modules);
        if (modules.Count == 0)
        {
            throw new ArgumentException("A shader filter program needs at least one module.", nameof(modules));
        }

        if (parameterCount < 0)
        {
            throw new ArgumentException("The parameter count cannot be negative.", nameof(parameterCount));
        }

        if (inputCount < 1 || inputCount > MAX_INPUT_COUNT)
        {
            throw new ArgumentException($"The input count must be from 1 to {MAX_INPUT_COUNT}.", nameof(inputCount));
        }

        var copy = new ShaderModuleDescriptor[modules.Count];
        for (int index = 0; index < copy.Length; index++)
        {
            copy[index] = modules[index];
        }

        Modules = copy;
        ParameterCount = parameterCount;
        InputCount = inputCount;
    }

    /// <summary>Gets the modules, one per shader format.</summary>
    public IReadOnlyList<ShaderModuleDescriptor> Modules { get; }

    /// <summary>Gets the number of parameter values each filter made from this program passes.</summary>
    public int ParameterCount { get; }

    /// <summary>Gets the number of inputs each filter made from this program passes.</summary>
    public int InputCount { get; }

    /// <summary>Returns the first module in <paramref name="accepted"/> order that the program has, or null when it has none of them.</summary>
    internal ShaderModuleDescriptor? FindModule(ReadOnlySpan<ShaderModuleFormat> accepted)
    {
        foreach (var format in accepted)
        {
            foreach (var module in Modules)
            {
                if (module.Format == format)
                {
                    return module;
                }
            }
        }

        return null;
    }
}

/// <summary>Runs a <see cref="ShaderFilterProgram"/> over its inputs with the given parameter values.</summary>
/// <remarks>
/// The shader may read any input pixel, so an element whose backdrop uses this filter reads and filters its whole box
/// whenever anything behind it changes. A backend with no module for its shader format cannot run the filter, and a
/// backdrop then draws its fallback brush.
/// </remarks>
public sealed class ShaderFilter : ImageFilter
{
    private readonly float[] _parameters;
    private readonly ImageFilter?[] _inputs;

    /// <summary>Creates a filter that runs a one-input <paramref name="program"/> over <paramref name="input"/>, or over the source layer when null.</summary>
    /// <exception cref="ArgumentException">
    /// The number of <paramref name="parameters"/> is not the program's <see cref="ShaderFilterProgram.ParameterCount"/>,
    /// or the program takes more than one input.
    /// </exception>
    public ShaderFilter(ShaderFilterProgram program, ReadOnlySpan<float> parameters, ImageFilter? input = null)
        : this(program, parameters, [input])
    {
    }

    /// <summary>Creates a filter that runs <paramref name="program"/> over <paramref name="inputs"/>, where null stands for the source layer.</summary>
    /// <exception cref="ArgumentException">
    /// The number of <paramref name="parameters"/> is not the program's <see cref="ShaderFilterProgram.ParameterCount"/>,
    /// or the number of <paramref name="inputs"/> is not its <see cref="ShaderFilterProgram.InputCount"/>.
    /// </exception>
    public ShaderFilter(ShaderFilterProgram program, ReadOnlySpan<float> parameters, IReadOnlyList<ImageFilter?> inputs)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(inputs);
        if (parameters.Length != program.ParameterCount)
        {
            throw new ArgumentException(
                $"The program takes {program.ParameterCount} parameters, but {parameters.Length} were given.", nameof(parameters));
        }

        if (inputs.Count != program.InputCount)
        {
            throw new ArgumentException(
                $"The program takes {program.InputCount} inputs, but {inputs.Count} were given.", nameof(inputs));
        }

        Program = program;
        _parameters = parameters.ToArray();
        _inputs = new ImageFilter?[inputs.Count];
        for (int index = 0; index < _inputs.Length; index++)
        {
            _inputs[index] = inputs[index];
        }
    }

    /// <summary>Gets the program the filter runs.</summary>
    public ShaderFilterProgram Program { get; }

    /// <summary>Gets the parameter values, in the order the program's constant block lays them out.</summary>
    public ReadOnlyMemory<float> Parameters => _parameters;

    /// <summary>Gets the first input filter, or <see langword="null"/> for the source layer.</summary>
    public ImageFilter? Input => _inputs[0];

    /// <inheritdoc/>
    public override IReadOnlyList<ImageFilter?> Inputs => (ImageFilter?[])_inputs.Clone();

    // Vectors ahead of the parameters: size and scale, the box, the corner radii, then placement and texture
    // coordinate transform for every input slot, so the parameters start at the same place for any input count.
    private const int HEADER_VECTOR_COUNT = 3 + (2 * ShaderFilterProgram.MAX_INPUT_COUNT);

    /// <summary>Gets the number of floats in the constant block of this filter.</summary>
    internal int ConstantCount => ConstantCountFor(_parameters.Length);

    /// <summary>Gets the number of floats in the constant block of a program with <paramref name="parameterCount"/> parameters.</summary>
    internal static int ConstantCountFor(int parameterCount) => (HEADER_VECTOR_COUNT + ((parameterCount + 3) / 4)) * 4;

    /// <summary>
    /// Runs every input through <paramref name="executor"/>, a node that appears twice only once; release the results
    /// with <see cref="ReleaseInputs"/>.
    /// </summary>
    internal FilterResult[] ExecuteInputs(IImageFilterExecutor executor, IImageFilterContext context)
    {
        var results = new FilterResult[_inputs.Length];
        int done = 0;
        try
        {
            for (; done < results.Length; done++)
            {
                var node = _inputs[done];
                FilterResult? repeated = null;
                for (int earlier = 0; earlier < done; earlier++)
                {
                    if (ReferenceEquals(_inputs[earlier], node))
                    {
                        repeated = results[earlier];
                        break;
                    }
                }

                if (repeated != null)
                {
                    results[done] = repeated;
                }
                else if (node == null)
                {
                    results[done] = context.Source;
                }
                else
                {
                    results[done] = executor.Execute(node, context);
                }
            }

            return results;
        }
        catch
        {
            ReleaseInputs(results.AsSpan(0, done), context);
            throw;
        }
    }

    /// <summary>Disposes the results <see cref="ExecuteInputs"/> made, leaving the source layer and repeats alone.</summary>
    internal static void ReleaseInputs(ReadOnlySpan<FilterResult> results, IImageFilterContext context)
    {
        for (int index = 0; index < results.Length; index++)
        {
            var result = results[index];
            if (result == null || ReferenceEquals(result, context.Source))
            {
                continue;
            }

            bool repeat = false;
            for (int earlier = 0; earlier < index; earlier++)
            {
                if (ReferenceEquals(results[earlier], result))
                {
                    repeat = true;
                    break;
                }
            }

            if (!repeat)
            {
                result.Dispose();
            }
        }
    }

    /// <summary>
    /// Writes the constant block for a run over <paramref name="inputs"/>, whose first one places the output; each
    /// input's texture coordinate transform follows <paramref name="coordinates"/>.
    /// </summary>
    internal void WriteConstants(Span<float> block, IImageFilterContext context, ReadOnlySpan<FilterResult> inputs,
        ShaderTextureCoordinates coordinates)
    {
        block.Clear();
        var output = inputs[0];
        int width = output.PixelWidth;
        int height = output.PixelHeight;
        block[0] = width;
        block[1] = height;
        block[2] = (float)context.LogicalToPixelScaleX;
        block[3] = inputs.Length;

        var bounds = output.Bounds;
        double toPixelsX = bounds.Width > 0 ? width / bounds.Width : 1.0;
        double toPixelsY = bounds.Height > 0 ? height / bounds.Height : 1.0;
        var defaultContext = context as DefaultFilterContext;
        if (defaultContext != null && defaultContext.ShapeBounds.HasValue)
        {
            var shape = defaultContext.ShapeBounds.Value;
            var corners = defaultContext.ShapeCornerRadius;
            block[4] = (float)((shape.X - bounds.X) * toPixelsX);
            block[5] = (float)((shape.Y - bounds.Y) * toPixelsY);
            block[6] = (float)((shape.Right - bounds.X) * toPixelsX);
            block[7] = (float)((shape.Bottom - bounds.Y) * toPixelsY);
            block[8] = (float)(corners.TopLeft * toPixelsX);
            block[9] = (float)(corners.TopRight * toPixelsX);
            block[10] = (float)(corners.BottomRight * toPixelsX);
            block[11] = (float)(corners.BottomLeft * toPixelsX);
        }
        else
        {
            block[6] = width;
            block[7] = height;
        }

        for (int index = 0; index < inputs.Length; index++)
        {
            var input = inputs[index];
            var slot = block.Slice(12 + (index * 8), 8);
            slot[0] = (float)((input.Bounds.X - bounds.X) * toPixelsX);
            slot[1] = (float)((input.Bounds.Y - bounds.Y) * toPixelsY);
            slot[2] = input.PixelWidth;
            slot[3] = input.PixelHeight;
            float inverseWidth = input.PixelWidth > 0 ? 1f / input.PixelWidth : 0f;
            float inverseHeight = input.PixelHeight > 0 ? 1f / input.PixelHeight : 0f;
            if (coordinates == ShaderTextureCoordinates.TopDown)
            {
                slot[4] = inverseWidth;
                slot[5] = inverseHeight;
            }
            else if (coordinates == ShaderTextureCoordinates.BottomUp)
            {
                slot[4] = inverseWidth;
                slot[5] = -inverseHeight;
                slot[7] = 1f;
            }
        }

        _parameters.CopyTo(block.Slice(HEADER_VECTOR_COUNT * 4));
    }
}

/// <summary>How a backend's texture coordinates run, for the transforms in a shader filter's constant block.</summary>
internal enum ShaderTextureCoordinates
{
    /// <summary>The shader finds texture coordinates another way, so the transforms are zero.</summary>
    None,

    /// <summary>Texture coordinates run from the top-left corner.</summary>
    TopDown,

    /// <summary>Texture coordinates run from the bottom-left corner, so a pixel row y maps to 1 - y / height.</summary>
    BottomUp,
}
