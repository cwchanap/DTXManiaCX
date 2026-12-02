#nullable enable

using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Song.Entities;
using DTXMania.Test.Helpers;
using Xunit;

namespace DTXMania.Test.ArchitectureGuards;

[Trait("Category", "Architecture")]
public sealed class Hpa805NullableContractTests
{
    [Theory]
    [InlineData(typeof(SongHierarchy), nameof(SongHierarchy.Title))]
    [InlineData(typeof(SongHierarchy), nameof(SongHierarchy.BreadcrumbPath))]
    [InlineData(typeof(SongScore), nameof(SongScore.DifficultyLabel))]
    [InlineData(typeof(SongScore), nameof(SongScore.ProgressBar))]
    public void NullableMappedStringProperties_ShouldUseNullableClrAnnotations(
        Type entityType,
        string propertyName)
    {
        var property = entityType.GetProperty(propertyName);
        Assert.NotNull(property);

        var nullability = new NullabilityInfoContext().Create(property!);

        Assert.Equal(NullabilityState.Nullable, nullability.WriteState);
    }

    [Theory]
    [InlineData(typeof(IResourceManager))]
    [InlineData(typeof(ResourceManager))]
    [InlineData(typeof(MockResourceManager))]
    public void TryLoadSoundOutParameter_ShouldDeclareNotNullWhenTrue(Type declaringType)
    {
        var method = declaringType.GetMethod(nameof(IResourceManager.TryLoadSound));
        Assert.NotNull(method);

        var parameter = method!.GetParameters().Single(p => p.IsOut);
        var attribute = parameter.GetCustomAttribute<NotNullWhenAttribute>();

        Assert.NotNull(attribute);
        Assert.True(attribute!.ReturnValue);
    }
}
