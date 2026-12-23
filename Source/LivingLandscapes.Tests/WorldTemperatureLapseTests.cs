using LivingLandscapes.Geology;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// #315 (temperature part): a world tile's temperature follows our altitude by the lapse rate alone (6.5 K per km), with
/// vanilla's own cooling taken out; nothing pulls it toward the tile's biome.
/// </summary>
public class WorldTemperatureLapseTests
{
    [Fact]
    public void SeaLevelTileWithNoVanillaCoolingIsUnchanged() =>
        Assert.Equal(0f, WorldAltitudeMath.TemperatureOffset(0f, 0f), 4);

    [Fact]
    public void ThousandMetresCoolsBySixAndAHalfKelvin() =>
        Assert.Equal(-6.5f, WorldAltitudeMath.TemperatureOffset(0f, 1000f), 4);

    /// <summary>Vanilla baked 10 K of cooling at its own elevation: it is added back, then our altitude's cooling is taken off.</summary>
    [Fact]
    public void VanillasCoolingIsReplacedByOurs() =>
        Assert.Equal(10f - 3.25f, WorldAltitudeMath.TemperatureOffset(10f, 500f), 4);

    /// <summary>A tile higher than vanilla thought is cooler, with no biome range to hold it back: 3000 m is 19.5 K colder than sea level.</summary>
    [Fact]
    public void AHighTileIsAsColdAsTheLawSays() =>
        Assert.Equal(-19.5f, WorldAltitudeMath.TemperatureOffset(0f, 3000f), 4);
}
