# Where every file sits in the master architecture document

One row per tracked file under `Source/`, `1.7/`, `Languages/` and `About/`. The box is a grid reference: row code plus stage number (for example `R10` is rivers and streams at stage 10; `X` boxes are on the shared page). `render.mjs` fails when a file is missing here, listed twice, or listed under a page or box that does not exist. A file that serves several stages is listed under the box where its main work happens.

| File | Page | Box | Role |
|---|---|---|---|
| `1.7/Defs/Climate/LocalClimate.xml` | 4-plants-and-colony | `C21` | Tuning values for local temperature from height, sun-facing slope and cold-air pooling |
| `1.7/Defs/EnvironmentLayerDefs/EnvironmentLayers.xml` | 5-shared | `X1` | Declares every environment layer, its worker, dependencies, overlay style and tuning |
| `1.7/Defs/EnvironmentLayerDefs/Sediment.xml` | 3-layers-ground-terrain | `S12` | Declares the alluvium thickness and grain size layers |
| `1.7/Defs/FeatureTypes/Landforms.xml` | 1-world-and-plan | `H5` | Feature types that set uplift and rock arrangement inside fuzzy regions |
| `1.7/Defs/FeatureTypes/PlainsFeatures.xml` | 1-world-and-plan | `H5` | Feature types that give low, gentle country its rock |
| `1.7/Defs/Flora/PlantEcology.xml` | 4-plants-and-colony | `P18` | Tuning values for the plant ecology layered on vanilla's spawner |
| `1.7/Defs/Geology/FloorSeepage.xml` | 3-layers-ground-terrain | `L12` | Tuning for water lost through the floor of closed hollows |
| `1.7/Defs/Geology/WorldAltitude.xml` | 1-world-and-plan | `H3` | Tuning for the smooth world altitude and its lapse-rate cooling |
| `1.7/Defs/GroundRules/GroundRules.xml` | 3-layers-ground-terrain | `T13` | Ordered rules that turn layer values into ground cover per cell |
| `1.7/Defs/GroundRules/GroundScatter.xml` | 4-plants-and-colony | `K19` | Rules for loose stones and material laid on the ground after plants |
| `1.7/Defs/MapGeneration/GenStepFilters.xml` | 3-layers-ground-terrain | `Z12` | Lists of vanilla generation steps and mutator shaping the mod leaves out |
| `1.7/Defs/ThingDefs/Cliffs.xml` | 3-layers-ground-terrain | `K15` | Defines the cliff building placed at height changes |
| `1.7/Defs/WaterRegimes/ChannelRegimes.xml` | 2-model-and-rivers | `R10` | Soft nudges to how readily channels divide, by local conditions |
| `1.7/Defs/WaterRegimes/WaterRegimes.xml` | 1-world-and-plan | `R4` | Map-scale water regimes chosen from tile facts and mutators |
| `1.7/Patches/ForestFungi.xml` | 4-plants-and-colony | `P19` | Adds forest versions of cave fungi that live in deep shade |
| `1.7/Patches/MixedBiomeEcotone.xml` | 3-layers-ground-terrain | `P14` | Attaches biome-border tuning to the mixed-biome tile mutator |
| `1.7/Patches/PlantFrostSensitivity.xml` | 4-plants-and-colony | `P21` | Marks frost-sensitive vanilla plants so cold kills them |
| `1.7/Patches/PlantHabitats.xml` | 4-plants-and-colony | `P18` | Gives each vanilla wild plant its water, light and soil needs |
| `1.7/Patches/PlantLight.xml` | 4-plants-and-colony | `P21` | Sets each wild plant's light needs for growth from its habitat |
| `1.7/Patches/PlantTemperature.xml` | 4-plants-and-colony | `P21` | Sets each plant's growth temperature limits |
| `1.7/Patches/RockProperties.xml` | 1-world-and-plan | `K6` | Gives vanilla rock types erosion resistance, solubility, silt and clay, and whether they narrow a river |
| `1.7/Patches/WorldTopologyOverlay.xml` | 1-world-and-plan | `H3` | Registers the world map's altitude overlay draw layer |
| `About/About.xml` | 5-shared | `X6` | Mod identity, supported versions, dependencies and load order |
| `Languages/English/Keyed/LivingLandscapes.xml` | 5-shared | `X6` | English text for settings, overlays and messages |
| `Source/ArtTools/generate_cliff_art.py` | 3-layers-ground-terrain | `K15` | Script that draws the cliff textures |
| `Source/ArtTools/png_min.py` | 3-layers-ground-terrain | `K15` | Small PNG reader and writer used by the art script |
| `Source/LivingLandscapes.Tests/BankSlumpTests.cs` | 2-model-and-rivers | `H10` | Unit tests for falling river banks |
| `Source/LivingLandscapes.Tests/BeachSandGrainTests.cs` | 2-model-and-rivers | `S10` | Unit tests for beach sand grain size |
| `Source/LivingLandscapes.Tests/BoundaryMathTests.cs` | 2-model-and-rivers | `R10` | Unit tests for map-edge boundary arithmetic |
| `Source/LivingLandscapes.Tests/CanopySunLawsTests.cs` | 4-plants-and-colony | `C18` | Unit tests for canopy sun and shade laws |
| `Source/LivingLandscapes.Tests/ChannelGeometryTests.cs` | 2-model-and-rivers | `R10` | Unit tests for a river's real depth, bed slope and water at every landscape scale |
| `Source/LivingLandscapes.Tests/ChannelLawsTests.cs` | 2-model-and-rivers | `R10` | Unit tests for river channel shape laws |
| `Source/LivingLandscapes.Tests/ClimateFieldTests.cs` | 4-plants-and-colony | `C17` | Unit tests for climate plane fitted across neighbouring tiles |
| `Source/LivingLandscapes.Tests/CoarseningUnderWeakerWaterTests.cs` | 2-model-and-rivers | `S10` | Unit tests for grain coarsening where water weakens |
| `Source/LivingLandscapes.Tests/CoastMathTests.cs` | 2-model-and-rivers | `H9` | Unit tests for coast and sea-floor arithmetic |
| `Source/LivingLandscapes.Tests/CodeFingerprintTests.cs` | 5-shared | `X6` | Unit tests for the hash of reachable code that guards stored test worlds |
| `Source/LivingLandscapes.Tests/ConfluencesTests.cs` | 2-model-and-rivers | `R10` | Unit tests for river junctions |
| `Source/LivingLandscapes.Tests/CoverReferenceTests.cs` | 4-plants-and-colony | `P21` | Unit tests for plant refill-rate arithmetic |
| `Source/LivingLandscapes.Tests/DeltaMathTests.cs` | 2-model-and-rivers | `R10` | Unit tests for delta arithmetic |
| `Source/LivingLandscapes.Tests/DepositLedgerTests.cs` | 2-model-and-rivers | `S10` | Unit tests for the ledger of deposited sediment |
| `Source/LivingLandscapes.Tests/DerivedHabitatRulesTests.cs` | 4-plants-and-colony | `P18` | Unit tests for habitat curves derived for plants without their own |
| `Source/LivingLandscapes.Tests/DryHollowBalanceTests.cs` | 3-layers-ground-terrain | `L12` | Unit tests for the dry-hollow water-balance check |
| `Source/LivingLandscapes.Tests/ErosionDepositCaptureTests.cs` | 2-model-and-rivers | `S7` | Unit tests for capture of deposits in the erosion model |
| `Source/LivingLandscapes.Tests/ErosionDepositTests.cs` | 2-model-and-rivers | `S7` | Unit tests for deposition in the erosion model |
| `Source/LivingLandscapes.Tests/ErosionLedgerTests.cs` | 2-model-and-rivers | `S7` | Unit tests for the erosion model's sediment ledger |
| `Source/LivingLandscapes.Tests/ErosionStepTests.cs` | 2-model-and-rivers | `H7` | Unit tests for one step of the erosion model |
| `Source/LivingLandscapes.Tests/FeatureRegionsTests.cs` | 1-world-and-plan | `H5` | Unit tests for feature regions and their weights |
| `Source/LivingLandscapes.Tests/FedBasinRulesTests.cs` | 2-model-and-rivers | `RW7` | Unit tests for basins fed by inflowing water |
| `Source/LivingLandscapes.Tests/FloorSeepageRulesTests.cs` | 3-layers-ground-terrain | `L12` | Unit tests for floor seepage in closed hollows |
| `Source/LivingLandscapes.Tests/FlowEnergyTests.cs` | 5-shared | `X6` | Unit tests for flow energy equations |
| `Source/LivingLandscapes.Tests/ForcedTileNotesTests.cs` | 5-shared | `X6` | Unit tests for log notes for forced test tiles |
| `Source/LivingLandscapes.Tests/FuelMoistureTests.cs` | 4-plants-and-colony | `P17` | Unit tests for fuel moisture for fire |
| `Source/LivingLandscapes.Tests/GradedPlainTests.cs` | 2-model-and-rivers | `H8` | Unit tests for graded plains |
| `Source/LivingLandscapes.Tests/GradedRisesTests.cs` | 2-model-and-rivers | `S10` | Unit tests for graded rises |
| `Source/LivingLandscapes.Tests/GrainLawsTests.cs` | 2-model-and-rivers | `S10` | Unit tests for grain size laws |
| `Source/LivingLandscapes.Tests/GrainLoadsTests.cs` | 2-model-and-rivers | `S10` | Unit tests for sediment loads by grain class |
| `Source/LivingLandscapes.Tests/GridMathTests.cs` | 5-shared | `X6` | Unit tests for shared grid arithmetic |
| `Source/LivingLandscapes.Tests/GroundAlluviumRulesTests.cs` | 3-layers-ground-terrain | `T13` | Unit tests for ground rules on river-laid sediment |
| `Source/LivingLandscapes.Tests/GroundRunoffTests.cs` | 2-model-and-rivers | `R10` | Unit tests for runoff over ground |
| `Source/LivingLandscapes.Tests/HydraulicsOneSlopeTests.cs` | 2-model-and-rivers | `R10` | Unit tests for river hydraulics using one slope |
| `Source/LivingLandscapes.Tests/HydraulicsTests.cs` | 2-model-and-rivers | `R10` | Unit tests for river hydraulics |
| `Source/LivingLandscapes.Tests/InvariantNineOwnDepositTests.cs` | 2-model-and-rivers | `S10` | Unit tests for the check that a river's deposits are its own |
| `Source/LivingLandscapes.Tests/JetKernelTests.cs` | 2-model-and-rivers | `S10` | Unit tests for the river-mouth jet spreading kernel |
| `Source/LivingLandscapes.Tests/JetProfileTests.cs` | 2-model-and-rivers | `S10` | Unit tests for the river-mouth jet profile |
| `Source/LivingLandscapes.Tests/JetProfileWeightsTests.cs` | 2-model-and-rivers | `S10` | Unit tests for weights of the river-mouth jet profile |
| `Source/LivingLandscapes.Tests/JunctionLawsTests.cs` | 2-model-and-rivers | `R10` | Unit tests for junction hydraulics laws |
| `Source/LivingLandscapes.Tests/LandscapeScaleTests.cs` | 5-shared | `X6` | Unit tests for the landscape scale law |
| `Source/LivingLandscapes.Tests/LivingLandscapes.Tests.csproj` | 5-shared | `X6` | Build project for the unit tests |
| `Source/LivingLandscapes.Tests/LooseGroundTests.cs` | 2-model-and-rivers | `K8` | Unit tests for loose ground cover |
| `Source/LivingLandscapes.Tests/MeanderGrowthTests.cs` | 2-model-and-rivers | `R10` | Unit tests for meander growth |
| `Source/LivingLandscapes.Tests/MouthLawsTests.cs` | 5-shared | `X6` | Unit tests for river mouth laws |
| `Source/LivingLandscapes.Tests/NaturalTileRequestTests.cs` | 5-shared | `X6` | Unit tests for asking a test world for a real river tile |
| `Source/LivingLandscapes.Tests/NoUpstreamSpreadTests.cs` | 2-model-and-rivers | `S10` | Unit tests for water and sediment never spreading upstream |
| `Source/LivingLandscapes.Tests/PhysicalDepositsTests.cs` | 2-model-and-rivers | `S10` | Unit tests for physical plausibility of deposits |
| `Source/LivingLandscapes.Tests/OrdinaryWaterTests.cs` | 2-model-and-rivers | `H10` | Unit tests for the ordinary river level, its slider and plants on the dry bed |
| `Source/LivingLandscapes.Tests/RankMathTests.cs` | 3-layers-ground-terrain | `O14` | Unit tests for ranking arithmetic |
| `Source/LivingLandscapes.Tests/RegionExpectationMathTests.cs` | 1-world-and-plan | `H5` | Unit tests for expected feature-region arithmetic |
| `Source/LivingLandscapes.Tests/RegionalSlopeMathTests.cs` | 1-world-and-plan | `H4` | Unit tests for regional slope arithmetic |
| `Source/LivingLandscapes.Tests/DivideReportTests.cs` | 1-world-and-plan | `H4` | Unit tests for the angles and compass headings of the world map reading report |
| `Source/LivingLandscapes.Tests/FloodPlainsTests.cs` | 2-model-and-rivers | `S10` | Unit tests for floods over the banks |
| `Source/LivingLandscapes.Tests/ReliefSourceTests.cs` | 2-model-and-rivers | `H7` | Unit tests for the counts behind the report on where the model's height comes from |
| `Source/LivingLandscapes.Tests/RichSoilTests.cs` | 3-layers-ground-terrain | `O14` | Unit tests for the rich soil law |
| `Source/LivingLandscapes.Tests/RiverBandTests.cs` | 1-world-and-plan | `RW5` | Unit tests for river band width and where rivers join |
| `Source/LivingLandscapes.Tests/RiverBedFormTests.cs` | 2-model-and-rivers | `H10` | Unit tests for the bed drawn under a river |
| `Source/LivingLandscapes.Tests/RiverBedFlowTests.cs` | 2-model-and-rivers | `H10` | Unit tests for the river bed made by moving water and sand |
| `Source/LivingLandscapes.Tests/RiverBedShapeTests.cs` | 2-model-and-rivers | `H10` | Unit tests for the laws of a river bed's shape and of depth at another width |
| `Source/LivingLandscapes.Tests/RiverBedTests.cs` | 2-model-and-rivers | `RW7` | Unit tests for a world river's forced course and the rivers' bodies of water |
| `Source/LivingLandscapes.Tests/RiverFlowTests.cs` | 2-model-and-rivers | `R10` | Unit tests for the depth and speed of a river from its flow |
| `Source/LivingLandscapes.Tests/RiverEntryLoadTests.cs` | 2-model-and-rivers | `S10` | Unit tests for the sediment a river brings onto the map and takes from its bed |
| `Source/LivingLandscapes.Tests/RiverEntryRulesTests.cs` | 2-model-and-rivers | `RW10` | Unit tests for where world rivers enter the map |
| `Source/LivingLandscapes.Tests/RiverHandOverTests.cs` | 2-model-and-rivers | `R10` | Unit tests for the hand-over of channels at a wider river's bank |
| `Source/LivingLandscapes.Tests/RiverSlopes.cs` | 2-model-and-rivers | `S10` | Test helper: the slope a test river enters on, and ground its water cuts loose |
| `Source/LivingLandscapes.Tests/RiverWidthTreesTests.cs` | 2-model-and-rivers | `R10` | Unit tests for river width by trees and hard rock |
| `Source/LivingLandscapes.Tests/SeaRoomLawsTests.cs` | 2-model-and-rivers | `S10` | Unit tests for room for sediment in the sea |
| `Source/LivingLandscapes.Tests/SedimentChecksTests.cs` | 2-model-and-rivers | `S10` | Unit tests for sediment self-checks |
| `Source/LivingLandscapes.Tests/SedimentSupplyLawsTests.cs` | 2-model-and-rivers | `S10` | Unit tests for sediment grain size and motion laws |
| `Source/LivingLandscapes.Tests/SeepTableTests.cs` | 3-layers-ground-terrain | `W12` | Unit tests for the seepage lookup table |
| `Source/LivingLandscapes.Tests/ShadeRadiusTests.cs` | 4-plants-and-colony | `C18` | Unit tests for plant shade radius rules |
| `Source/LivingLandscapes.Tests/SharedEquationsPhysicalTests.cs` | 5-shared | `X6` | Unit tests for physical sanity of shared equations |
| `Source/LivingLandscapes.Tests/SpillPathsTests.cs` | 2-model-and-rivers | `R7` | Unit tests for paths water takes when a hollow spills |
| `Source/LivingLandscapes.Tests/StageAgreementTests.cs` | 2-model-and-rivers | `R10` | Unit tests for the counts behind the report comparing the model's water with the map's |
| `Source/LivingLandscapes.Tests/StandingTests.cs` | 2-model-and-rivers | `L10` | Unit tests for still (standing) water |
| `Source/LivingLandscapes.Tests/ThermalRangeTests.cs` | 4-plants-and-colony | `P18` | Unit tests for plant growth across the year's temperatures |
| `Source/LivingLandscapes.Tests/ThroughflowTests.cs` | 3-layers-ground-terrain | `O14` | Unit tests for water passing through lakes |
| `Source/LivingLandscapes.Tests/TopologyBandMathTests.cs` | 5-shared | `X6` | Unit tests for height bands of the topology overlay |
| `Source/LivingLandscapes.Tests/UnityShim.cs` | 5-shared | `X6` | Stand-in Unity types so tests run without the game |
| `Source/LivingLandscapes.Tests/UpstreamEdgeTests.cs` | 2-model-and-rivers | `R7` | Unit tests for upstream map edges |
| `Source/LivingLandscapes.Tests/VerseShim.cs` | 5-shared | `X6` | Stand-in RimWorld types so tests run without the game |
| `Source/LivingLandscapes.Tests/WadingTests.cs` | 3-layers-ground-terrain | `R13` | Unit tests for the wading law, water speed across a river's width, and the deep-water ground rules |
| `Source/LivingLandscapes.Tests/WaterBalanceMathTests.cs` | 1-world-and-plan | `L4` | Unit tests for closed-basin water balance |
| `Source/LivingLandscapes.Tests/WaterDefinitionTests.cs` | 3-layers-ground-terrain | `L13` | Unit tests for the one definition of what counts as water |
| `Source/LivingLandscapes.Tests/WaterFeatureMathTests.cs` | 1-world-and-plan | `H5` | Unit tests for water feature arithmetic |
| `Source/LivingLandscapes.Tests/WaterFieldTests.cs` | 3-layers-ground-terrain | `W13` | Unit tests for how water sources combine into wetness |
| `Source/LivingLandscapes.Tests/WaterFormulaOnceTests.cs` | 3-layers-ground-terrain | `W13` | Unit tests for the water formula existing in one place only |
| `Source/LivingLandscapes.Tests/WaterMomentumTests.cs` | 2-model-and-rivers | `R10` | Unit tests for water momentum |
| `Source/LivingLandscapes.Tests/WaterPassageTests.cs` | 2-model-and-rivers | `RW10` | Unit tests for the narrowest point of a way through water |
| `Source/LivingLandscapes.Tests/WatershedMathTests.cs` | 1-world-and-plan | `RW2` | Unit tests for world watershed arithmetic |
| `Source/LivingLandscapes.Tests/WorldAltitudeMathTests.cs` | 1-world-and-plan | `H3` | Unit tests for world altitude arithmetic |
| `Source/LivingLandscapes.Tests/WorldRiverCheckTests.cs` | 2-model-and-rivers | `RW10` | Unit tests for the world-river reaches-the-exit check |
| `Source/LivingLandscapes.Tests/WorldTemperatureLapseTests.cs` | 1-world-and-plan | `C3` | Unit tests for cooling of tile temperature with altitude |
| `Source/LivingLandscapes.Tests/WorldWidthTests.cs` | 3-layers-ground-terrain | `RW16` | Unit tests for river width taken from the world |
| `Source/LivingLandscapes/Climate/ClimateSlide.cs` | 4-plants-and-colony | `C17` | Temperature and rainfall sliding across a mixed-biome map from neighbouring tiles |
| `Source/LivingLandscapes/Climate/LocalClimateDef.cs` | 4-plants-and-colony | `C21` | Data class holding local climate tuning from XML |
| `Source/LivingLandscapes/Climate/MapComponent_LocalClimate.cs` | 4-plants-and-colony | `C21` | Per-cell temperature offset from height, sun-facing slope and cold-air pooling |
| `Source/LivingLandscapes/Compatibility/MapPreviewCompat.cs` | 1-world-and-plan | `Z1` | Lets the Map Preview mod build the environment component for previews |
| `Source/LivingLandscapes/Compatibility/RealisticPlanets2Rivers.cs` | 1-world-and-plan | `R3` | Reads Realistic Planets 2's river flow and drainage by reflection, lakes joined to where they spill, and tile areas |
| `Source/LivingLandscapes/Compatibility/RealisticPlanets2Terrain.cs` | 1-world-and-plan | `H4` | Reads Realistic Planets 2's divide and roughness of a tile by reflection; report only |
| `Source/LivingLandscapes/Compatibility/TerrainGenerationMods.cs` | 1-world-and-plan | `Z1` | Detects other mods patching terrain generation and reports unsupported ones |
| `Source/LivingLandscapes/DevTools/AggradationDiagnosis.cs` | 2-model-and-rivers | `S10` | Measures what the river bed-raising passes did to a patch |
| `Source/LivingLandscapes/DevTools/BuildStamp.cs` | 5-shared | `X5` | Logs which folder, branch, commit and DLL is running |
| `Source/LivingLandscapes/DevTools/CliffReport.cs` | 3-layers-ground-terrain | `K15` | Test summary lines counting cliffs and their bands |
| `Source/LivingLandscapes/DevTools/CodeFingerprint.cs` | 5-shared | `X5` | Hashes the code some methods can run, to tell whether a stored test world is still valid |
| `Source/LivingLandscapes/DevTools/DryHollowBalance.cs` | 3-layers-ground-terrain | `L12` | Checks whether a dry closed hollow should hold a lake |
| `Source/LivingLandscapes/DevTools/EnvironmentDebugActions.cs` | 5-shared | `X4` | Dev menu actions for layers, overlays and recomputing |
| `Source/LivingLandscapes/DevTools/ErosionGridExport.cs` | 2-model-and-rivers | `H7` | Exports the erosion model's own grids for measuring |
| `Source/LivingLandscapes/DevTools/FeatureRegionReport.cs` | 1-world-and-plan | `H5` | Summary lines and raw exports for feature regions |
| `Source/LivingLandscapes/DevTools/FloraMetrics.cs` | 4-plants-and-colony | `P19` | Measures plant cover, clumps and variety for test scripts |
| `Source/LivingLandscapes/DevTools/FlowDebugActions.cs` | 4-plants-and-colony | `R17` | Dev tests for the water flow animation |
| `Source/LivingLandscapes/DevTools/ForcedTileNotes.cs` | 5-shared | `X5` | Log text explaining forced test tiles' river and coast mutators |
| `Source/LivingLandscapes/DevTools/GlowCheckDebugActions.cs` | 4-plants-and-colony | `C21` | Dev action placing glowing fungi and logging the light grid |
| `Source/LivingLandscapes/DevTools/Invariants.cs` | 2-model-and-rivers | `R10` | Checks water rules on a generated map: rivers never climb, lakes in hollows; reports how far the model and the river step agree about water |
| `Source/LivingLandscapes/DevTools/LayerImageExporter.cs` | 5-shared | `X5` | Writes every layer to pictures plus a text summary |
| `Source/LivingLandscapes/DevTools/MapRenderExporter.cs` | 5-shared | `X5` | Writes one picture of the whole map as the game draws it |
| `Source/LivingLandscapes/DevTools/NaturalTileFinder.cs` | 5-shared | `X5` | Starts a test run on a real tile of the generated world, or ends the run with the reason |
| `Source/LivingLandscapes/DevTools/NaturalTileRequest.cs` | 5-shared | `X5` | Decides whether a world tile has the rivers and features a test asks for |
| `Source/LivingLandscapes/DevTools/PlantBenchmark.cs` | 4-plants-and-colony | `P21` | Times the plant spawner and habitat operations |
| `Source/LivingLandscapes/DevTools/RiverMetrics.cs` | 2-model-and-rivers | `RW10` | Writes numbers describing rivers and valleys for comparing builds |
| `Source/LivingLandscapes/DevTools/SavedTestWorld.cs` | 5-shared | `X5` | Test runs: stores a generated world with its exact values and loads it again |
| `Source/LivingLandscapes/DevTools/SavedTestWorldKey.cs` | 5-shared | `X5` | Lists everything a stored test world depends on; any change makes the world again |
| `Source/LivingLandscapes/DevTools/SpawnerTrace.cs` | 4-plants-and-colony | `P21` | Traces each wild-plant spawn attempt in a watched area |
| `Source/LivingLandscapes/DevTools/TerrainInvariants.cs` | 3-layers-ground-terrain | `L12` | Terrain measurements reported in the export summary |
| `Source/LivingLandscapes/DevTools/TestRun.cs` | 5-shared | `X5` | Runs automated exports, benchmarks and quit from launch arguments |
| `Source/LivingLandscapes/DevTools/TimeDebugActions.cs` | 4-plants-and-colony | `Z21` | Dev menu actions for the mod's clock |
| `Source/LivingLandscapes/DevTools/WaterPassage.cs` | 2-model-and-rivers | `RW10` | Measures how wide the narrowest point is on the widest way by water between two places |
| `Source/LivingLandscapes/DevTools/WorldAltitudeReport.cs` | 1-world-and-plan | `H3` | Measures smoothness of world tile altitudes |
| `Source/LivingLandscapes/DevTools/WorldWaterReport.cs` | 1-world-and-plan | `RW2` | Counts the world's rivers, lakes and seas |
| `Source/LivingLandscapes/DevTools/WorldWatershedReport.cs` | 1-world-and-plan | `RW2` | Counts what the world watershed rule would add to rivers |
| `Source/LivingLandscapes/Environment/EnvironmentContext.cs` | 3-layers-ground-terrain | `Z12` | Gives a layer worker the map and the layers it depends on |
| `Source/LivingLandscapes/Environment/EnvironmentGrid.cs` | 4-plants-and-colony | `Z22` | Stores one layer's values compactly and saves them with the map |
| `Source/LivingLandscapes/Environment/EnvironmentLayerDef.cs` | 5-shared | `X1` | Data class describing one layer: worker, dependencies, precision, overlay |
| `Source/LivingLandscapes/Environment/EnvironmentLayerDefOf.cs` | 5-shared | `X1` | Named references to the layer definitions |
| `Source/LivingLandscapes/Environment/EnvironmentLayerOrder.cs` | 3-layers-ground-terrain | `Z12` | Sorts layers so each comes after those it depends on |
| `Source/LivingLandscapes/Environment/EnvironmentLayerWorker.cs` | 3-layers-ground-terrain | `Z12` | Base class for layer workers, with the stage each computes at |
| `Source/LivingLandscapes/Environment/GenerationStage.cs` | 3-layers-ground-terrain | `Z12` | The two points in map generation where layers are computed |
| `Source/LivingLandscapes/Environment/MapComponent_Environment.cs` | 3-layers-ground-terrain | `Z12` | Holds, computes and saves all layers and unsaved hand-over fields |
| `Source/LivingLandscapes/Flora/CanopySun.cs` | 4-plants-and-colony | `C18` | Sun height, direction and cloud cover for canopy shade |
| `Source/LivingLandscapes/Flora/CoverReference.cs` | 4-plants-and-colony | `P21` | Arithmetic for how fast plants refill bare ground |
| `Source/LivingLandscapes/Flora/DerivedHabitatRules.cs` | 4-plants-and-colony | `P18` | Derives habitat curves for plants without their own XML |
| `Source/LivingLandscapes/Flora/HabitatSampler.cs` | 4-plants-and-colony | `P18` | Reads water and light from layers for plant fitness |
| `Source/LivingLandscapes/Flora/MapComponent_Ecology.cs` | 4-plants-and-colony | `P18` | Live plant ecology state: fitness, cluster and shade grids, occupancy |
| `Source/LivingLandscapes/Flora/MapComponent_StandAge.cs` | 4-plants-and-colony | `P21` | Saved stand age in play, reset by fire and felling, held young on a river's dry bed |
| `Source/LivingLandscapes/Flora/PlantEcologyDef.cs` | 4-plants-and-colony | `P18` | Data class holding plant ecology tuning from XML |
| `Source/LivingLandscapes/Flora/PlantHabitat.cs` | 4-plants-and-colony | `P18` | Data class for a plant's habitat needs and vegetation layer |
| `Source/LivingLandscapes/Flora/PlantSeeder.cs` | 4-plants-and-colony | `P18` | Initial planting of clustering species as parents and offspring |
| `Source/LivingLandscapes/Flora/SectionLayer_CanopyShade.cs` | 4-plants-and-colony | `C21` | Draws the dark shade layer on ground under tree crowns |
| `Source/LivingLandscapes/Flora/ShadeRadiusRules.cs` | 4-plants-and-colony | `C18` | Works out how far a plant's shade spreads |
| `Source/LivingLandscapes/Flora/ThermalGrowth.cs` | 4-plants-and-colony | `P18` | A species' yearly growth in the place's temperatures |
| `Source/LivingLandscapes/GameComponent_LivingTime.cs` | 4-plants-and-colony | `Z21` | The mod's own saved clock, which can run faster for testing |
| `Source/LivingLandscapes/Gameplay/Ecotone.cs` | 3-layers-ground-terrain | `P14` | Decides the biome per cell on mixed-biome maps |
| `Source/LivingLandscapes/Gameplay/SlopeMovement.cs` | 4-plants-and-colony | `T21` | Extra walking time for climbing slopes |
| `Source/LivingLandscapes/Geology/BankSlump.cs` | 2-model-and-rivers | `H10` | Undercut banks of loose ground fall, to a gentler slope where wet; how high loose ground can stand beside a river |
| `Source/LivingLandscapes/Geology/BankStrengthSettings.cs` | 2-model-and-rivers | `R10` | What river banks withstand, by the ground they are made of |
| `Source/LivingLandscapes/Geology/BoundaryMath.cs` | 2-model-and-rivers | `R10` | How much water the map's own channels may carry without a world river |
| `Source/LivingLandscapes/Geology/Building_Cliff.cs` | 3-layers-ground-terrain | `K15` | The cliff building placed on the high side of a height step |
| `Source/LivingLandscapes/Geology/ChannelGeometry.cs` | 2-model-and-rivers | `R10` | A river's real width, depth, slope and roughness from its flow, gravel and banks, and the width it is drawn |
| `Source/LivingLandscapes/Geology/CliffDefs.cs` | 3-layers-ground-terrain | `K15` | Handles to the cliff band and cliff steps building definitions |
| `Source/LivingLandscapes/Geology/CliffPlan.cs` | 3-layers-ground-terrain | `K14` | Plan of where cliffs go and which neighbours are lower |
| `Source/LivingLandscapes/Geology/CoastMath.cs` | 2-model-and-rivers | `H9` | Conversions that keep the sea as the erosion model's base level |
| `Source/LivingLandscapes/Geology/Coastline.cs` | 2-model-and-rivers | `H9` | Coast and sea floor writer; sea, beach and water cell masks |
| `Source/LivingLandscapes/Geology/ConfluenceZones.cs` | 2-model-and-rivers | `R10` | Game-free slow and fast zones where a tributary joins a channel |
| `Source/LivingLandscapes/Geology/Confluences.cs` | 2-model-and-rivers | `R10` | Finds river junctions and applies their speed zones and scour |
| `Source/LivingLandscapes/Geology/DeltaMath.cs` | 2-model-and-rivers | `R10` | Small delta formulas used to measure river mouths for the log |
| `Source/LivingLandscapes/Geology/DepositLedger.cs` | 2-model-and-rivers | `S10` | Books of where each round's river sediment was laid or left |
| `Source/LivingLandscapes/Geology/Drainage.cs` | 3-layers-ground-terrain | `R12` | Map drainage on the finished ground: hollow fill, spill levels, upslope area |
| `Source/LivingLandscapes/Geology/ErosionDeposit.cs` | 2-model-and-rivers | `S7` | Landscape model's deposition of river load down the drainage tree |
| `Source/LivingLandscapes/Geology/ErosionFields.cs` | 2-model-and-rivers | `S8` | Erosion model's extra fields handed to the layer workers |
| `Source/LivingLandscapes/Geology/ErosionLedger.cs` | 2-model-and-rivers | `S7` | Landscape model's sediment ledger over the whole erosion run |
| `Source/LivingLandscapes/Geology/ErosionStep.cs` | 2-model-and-rivers | `H7` | Landscape model's routing and stream-power erosion step, in single precision |
| `Source/LivingLandscapes/Geology/Features/ConditionCombine.cs` | 1-world-and-plan | `H5` | Combines overlapping feature regions' contributions to each natural condition |
| `Source/LivingLandscapes/Geology/Features/FeatureConditions.cs` | 1-world-and-plan | `H5` | List of natural conditions a feature type may change |
| `Source/LivingLandscapes/Geology/Features/FeaturePlan.cs` | 1-world-and-plan | `H5` | Places feature regions on a map and resolves their contributions |
| `Source/LivingLandscapes/Geology/Features/FeatureRequirements.cs` | 1-world-and-plan | `H5` | World facts a feature type requires before it is planned |
| `Source/LivingLandscapes/Geology/Features/FeatureShapeMath.cs` | 1-world-and-plan | `H5` | Game-free shapes and smooth falloff of feature regions |
| `Source/LivingLandscapes/Geology/Features/FeatureSwitches.cs` | 1-world-and-plan | `H5` | Test-run switches that change what feature regions are planned from |
| `Source/LivingLandscapes/Geology/Features/FeatureTypeDef.cs` | 1-world-and-plan | `H5` | XML definition of a feature type: anchor, placement, contributions |
| `Source/LivingLandscapes/Geology/Features/PlannedRegions.cs` | 1-world-and-plan | `H5` | Numbered table of a map's feature regions, handed to layers |
| `Source/LivingLandscapes/Geology/Features/RegionExpectationMath.cs` | 1-world-and-plan | `H5` | Where a cell lies relative to a feature region, for reports |
| `Source/LivingLandscapes/Geology/Features/TimeWindow.cs` | 1-world-and-plan | `H5` | When during the erosion run a feature contribution acts |
| `Source/LivingLandscapes/Geology/Features/ValleyWidth.cs` | 1-world-and-plan | `RW5` | Width of a world river's valley from land ruggedness and river size |
| `Source/LivingLandscapes/Geology/Features/WorldRiverBand.cs` | 1-world-and-plan | `RW5` | World river's valley corridor on the model grid, before ground exists |
| `Source/LivingLandscapes/Geology/Features/WorldRiverCourse.cs` | 1-world-and-plan | `RW5` | Grows the world river's centre line between its edge crossings; finds where world rivers first touch and join |
| `Source/LivingLandscapes/Geology/FedBasinRules.cs` | 2-model-and-rivers | `RW7` | Reopens a closed basin that a world river runs into |
| `Source/LivingLandscapes/Geology/FeedbackSettings.cs` | 2-model-and-rivers | `S10` | Tuning of the river step's sediment feedback rounds |
| `Source/LivingLandscapes/Geology/FloorSeepageDef.cs` | 3-layers-ground-terrain | `L12` | XML table of seepage through lake floors by floor class |
| `Source/LivingLandscapes/Geology/FloorSeepageGrid.cs` | 3-layers-ground-terrain | `L12` | Each cell's lake-floor class and seepage from alluvium, soil or rock |
| `Source/LivingLandscapes/Geology/FloorSeepageRules.cs` | 3-layers-ground-terrain | `L12` | Rules sorting ground into floor classes and capping seepage |
| `Source/LivingLandscapes/Geology/FlowWriter.cs` | 4-plants-and-colony | `R17` | Writes moving water's direction into vanilla's river flow map |
| `Source/LivingLandscapes/Geology/GenerationTimes.cs` | 2-model-and-rivers | `Z7` | Stage timings of the last map generation, for the metrics export |
| `Source/LivingLandscapes/Geology/GeologicalTerrain.cs` | 1-world-and-plan | `Z4` | Decides if a map gets the mod's terrain or inferred height |
| `Source/LivingLandscapes/Geology/GradedPlain.cs` | 2-model-and-rivers | `H8` | Gives the land the world river's fall, in place of the regional tilt, when model heights become metres |
| `Source/LivingLandscapes/Geology/GridMath.cs` | 5-shared | `X3` | Shared raster toolbox: blur, distance, hollow fill, flow accumulation, slope |
| `Source/LivingLandscapes/Geology/GroundCover.cs` | 3-layers-ground-terrain | `T13` | List of ground classes the geology places itself |
| `Source/LivingLandscapes/Geology/GroundRules.cs` | 3-layers-ground-terrain | `T13` | XML ground rules that classify each cell from its field values |
| `Source/LivingLandscapes/Geology/GroundRunoff.cs` | 2-model-and-rivers | `R10` | Share of rain each cell sheds from rock strength and slope |
| `Source/LivingLandscapes/Geology/GroundScatter.cs` | 4-plants-and-colony | `K19` | Lays loose rocks and stones on the ground by XML rules |
| `Source/LivingLandscapes/Geology/GroundWriter.cs` | 3-layers-ground-terrain | `O14` | Overwrites vanilla's fertility grid from wetness and throughflow; marks rich soil by the soil law |
| `Source/LivingLandscapes/Geology/HeightInference.cs` | 2-model-and-rivers | `H11` | Off mode: infers a height from vanilla's finished terrain |
| `Source/LivingLandscapes/Geology/Hydraulics.cs` | 2-model-and-rivers | `R10` | Reach slope, water speed and momentum of a routed network, defined once |
| `Source/LivingLandscapes/Geology/JetKernel.cs` | 2-model-and-rivers | `S10` | Where a river entering still water lays its load |
| `Source/LivingLandscapes/Geology/JetProfile.cs` | 2-model-and-rivers | `S10` | River jet spreading and slowing as it enters still water |
| `Source/LivingLandscapes/Geology/LandscapeGenerator.cs` | 2-model-and-rivers | `H7` | Landscape model: erosion on the coarse grid, heights to metres, hand-offs |
| `Source/LivingLandscapes/Geology/LandscapeScaleRules.cs` | 5-shared | `X1` | The landscape scale's rules that are not laws, as plain arithmetic: the ceiling on lengths that follow river width |
| `Source/LivingLandscapes/Geology/LandscapeScaleSettings.cs` | 5-shared | `X1` | The landscape scale's values from XML and the scale that applies to the next map |
| `Source/LivingLandscapes/Geology/LooseGround.cs` | 2-model-and-rivers | `K8` | Blends exported rock erodibility toward loose sediment where deposits lie |
| `Source/LivingLandscapes/Geology/MeanderGrowth.cs` | 2-model-and-rivers | `R10` | Game-free growth of river bends by bank wear, for the age of the river |
| `Source/LivingLandscapes/Geology/Meanders.cs` | 2-model-and-rivers | `R10` | Grows meanders on the map's channels for the age of the river |
| `Source/LivingLandscapes/Geology/OrdinaryWater.cs` | 2-model-and-rivers | `H10` | The level rivers stand at on an ordinary day, on the bed their full flow made |
| `Source/LivingLandscapes/Geology/OrdinaryWaterSettings.cs` | 2-model-and-rivers | `H10` | The ordinary day's share of the full flow and the range of the player's slider |
| `Source/LivingLandscapes/Geology/Outlets.Keeping.cs` | 2-model-and-rivers | `R7` | Game-free part of the outlet rules, for unit tests |
| `Source/LivingLandscapes/Geology/Outlets.cs` | 2-model-and-rivers | `R7` | Where water may leave a grid and at what level |
| `Source/LivingLandscapes/Geology/RankMath.cs` | 3-layers-ground-terrain | `O14` | Maps a score by rank onto vanilla's fertility distribution |
| `Source/LivingLandscapes/Geology/RegionalSlopeMath.cs` | 1-world-and-plan | `H4` | Which way the map's region slopes, from neighbouring world tiles |
| `Source/LivingLandscapes/Geology/DivideReport.cs` | 1-world-and-plan | `H4` | Words and angles of the report on what Realistic Planets 2 says about a tile; report only |
| `Source/LivingLandscapes/Geology/FloodPlains.cs` | 2-model-and-rivers | `S10` | The ground each river floods, and what floods lay there and how high |
| `Source/LivingLandscapes/Geology/SheetSolver.cs` | 2-model-and-rivers | `S10` | Works the flood water and its load out over all plains until they have settled; numerical only |
| `Source/LivingLandscapes/Geology/ReliefSource.cs` | 2-model-and-rivers | `H7` | Measures how much of the model land's height differences follow uneven uplift and how much rock was removed; report only |
| `Source/LivingLandscapes/Geology/RichSoil.cs` | 3-layers-ground-terrain | `O14` | Decides whether soil is rich from grains, depth, groundwater and climate |
| `Source/LivingLandscapes/Geology/RiverBed.cs` | 2-model-and-rivers | `RW7` | Forced course of a world river; which channel lies in which river's water, and the hand-over at the bank (also R10, RW10) |
| `Source/LivingLandscapes/Geology/RiverBedForm.cs` | 2-model-and-rivers | `H10` | Shape of a river's bed across its width: flat, leaning in bends, rising at the banks |
| `Source/LivingLandscapes/Geology/RiverBedFlow.cs` | 2-model-and-rivers | `H10` | River bed worked out from moving water and sand: sandbars, deep outer banks |
| `Source/LivingLandscapes/Geology/RiverBedReach.cs` | 2-model-and-rivers | `H10` | Lays one river of the map on the moving-bed grid and reads its depths back |
| `Source/LivingLandscapes/Geology/RiverCourse.cs` | 1-world-and-plan | `RW4` | World river's painted width and polyline reduction to segments |
| `Source/LivingLandscapes/Geology/RiverEntryRules.cs` | 2-model-and-rivers | `RW10` | Where rivers enter the map and whether tributaries join the exit river |
| `Source/LivingLandscapes/Geology/RiverExitRule.cs` | 2-model-and-rivers | `RW10` | Independent yardstick for where the world river should leave, for checks |
| `Source/LivingLandscapes/Geology/RiverFlow.cs` | 2-model-and-rivers | `R10` | Depth and speed of every river from its flow, width and fall |
| `Source/LivingLandscapes/Geology/RiverGravelSettings.cs` | 1-world-and-plan | `R4` | Size of the gravel rivers carry, from the hills and rock upstream |
| `Source/LivingLandscapes/Geology/RiverNetwork.cs` | 2-model-and-rivers | `R7` | Landscape model's channel network settings and channel courses |
| `Source/LivingLandscapes/Geology/RiverSupply.cs` | 1-world-and-plan | `RW4` | Slope, land and mud of the world tile a river comes from |
| `Source/LivingLandscapes/Geology/RowTeam.cs` | 2-model-and-rivers | `H10` | Threads that share the rows of the moving-bed calculation |
| `Source/LivingLandscapes/Geology/RiverSystem.cs` | 2-model-and-rivers | `R11` | River step's result: channels, water level, flow, deposits, handed on |
| `Source/LivingLandscapes/Geology/RockProperties.cs` | 1-world-and-plan | `K6` | XML properties of each rock type used by the geology |
| `Source/LivingLandscapes/Geology/RockStrata.cs` | 1-world-and-plan | `K6` | Rock beds: how layers lie and which rock is at a point |
| `Source/LivingLandscapes/Geology/ScatterPlacement.cs` | 4-plants-and-colony | `K19` | Game-free test of where a scatter rule may lay its thing |
| `Source/LivingLandscapes/Geology/Sediment.Grains.cs` | 2-model-and-rivers | `S10` | River sediment carried as separate gravel, sand and fines loads |
| `Source/LivingLandscapes/Geology/Sediment.cs` | 2-model-and-rivers | `S10` | River sediment budget and laying of deposits on the map |
| `Source/LivingLandscapes/Geology/SedimentChecks.cs` | 2-model-and-rivers | `S10` | Measurement-only books of the sediment laying step per grain class |
| `Source/LivingLandscapes/Geology/SedimentLayers.cs` | 2-model-and-rivers | `S10` | Writes alluvium and grain size fields from the deposit ledger |
| `Source/LivingLandscapes/Geology/SoilModel.cs` | 3-layers-ground-terrain | `O12` | Soil depth and bare bedrock exposure model |
| `Source/LivingLandscapes/Geology/SpillPaths.cs` | 2-model-and-rivers | `R7` | How water leaves a hollow over the lowest point of its rim |
| `Source/LivingLandscapes/Geology/StandIns.cs` | 3-layers-ground-terrain | `Z12` | Lists vanilla steps that draw features directly, skipped in On mode |
| `Source/LivingLandscapes/Geology/StageAgreement.cs` | 2-model-and-rivers | `R10` | Counts how far the landscape model and the map river step agree about water; report only |
| `Source/LivingLandscapes/Geology/Standing.cs` | 2-model-and-rivers | `L10` | The one test for standing water in the river step |
| `Source/LivingLandscapes/Geology/StrataRockNoise.cs` | 3-layers-ground-terrain | `K14` | Stands in for vanilla's rock noise so rock follows the beds |
| `Source/LivingLandscapes/Geology/Terraces.cs` | 3-layers-ground-terrain | `H12` | Terraced height levels and plan from the landform |
| `Source/LivingLandscapes/Geology/TerrainChannelSettings.cs` | 2-model-and-rivers | `R10` | All tuning of the map river step and per-biome absorption |
| `Source/LivingLandscapes/Geology/TerrainChannels.DeltaShape.cs` | 2-model-and-rivers | `S10` | Read-only measurement of the land rivers built into the sea |
| `Source/LivingLandscapes/Geology/TerrainChannels.Drain.cs` | 2-model-and-rivers | `R10` | River step stage 1: hollow fill, receivers, inflow from beyond the map |
| `Source/LivingLandscapes/Geology/TerrainChannels.Feedback.cs` | 2-model-and-rivers | `S10` | River step feedback: deposits raise the ground between routing rounds |
| `Source/LivingLandscapes/Geology/TerrainChannels.Impact.cs` | 2-model-and-rivers | `H10` | River step impact: water deflects or erodes the bank it hits |
| `Source/LivingLandscapes/Geology/TerrainChannels.Paint.cs` | 2-model-and-rivers | `H10` | River step carving: channels cut into ground, sections of a river blended, spring pools |
| `Source/LivingLandscapes/Geology/TerrainChannels.Report.cs` | 2-model-and-rivers | `R10` | Log measures of the world river's network, branches and deltas |
| `Source/LivingLandscapes/Geology/TerrainChannels.Route.cs` | 2-model-and-rivers | `R10` | River step stage 2: how much water each cell carries |
| `Source/LivingLandscapes/Geology/TerrainChannels.Shape.cs` | 2-model-and-rivers | `R10` | River step stage 3: channel width (water, gravel bed, bank ground, trees, hard rock), depth and valley floor |
| `Source/LivingLandscapes/Geology/TerrainChannels.Trace.cs` | 2-model-and-rivers | `R10` | River step stage 5: routed cells become channel centre lines |
| `Source/LivingLandscapes/Geology/TerrainChannels.cs` | 2-model-and-rivers | `R10` | Map river step entry point: runs the rounds and assembles the result |
| `Source/LivingLandscapes/Geology/TerrainFeatures.cs` | 2-model-and-rivers | `H11` | What a cell's vanilla terrain says about the ground, for inferred height |
| `Source/LivingLandscapes/Geology/Throughflow.cs` | 3-layers-ground-terrain | `O14` | Soil enrichment by water moving through it along drainage lines |
| `Source/LivingLandscapes/Geology/VanillaTerrainWriter.cs` | 3-layers-ground-terrain | `T14` | Classifies cells by ground rules, overwrites vanilla's elevation grid, plans cliffs |
| `Source/LivingLandscapes/Geology/WadingField.cs` | 3-layers-ground-terrain | `R13` | Speed of running water per cell and the wading number the deep-water rules test; holds the two wading limits |
| `Source/LivingLandscapes/Geology/WaterBalance.cs` | 1-world-and-plan | `L4` | Reads a map's climate for the closed-hollow lake water balance |
| `Source/LivingLandscapes/Geology/WaterBalanceMath.cs` | 1-world-and-plan | `L4` | Arithmetic of a closed hollow's lake share and lake level |
| `Source/LivingLandscapes/Geology/WaterDefinition.cs` | 3-layers-ground-terrain | `L13` | The one definition of water for distance-to-water and river clearing |
| `Source/LivingLandscapes/Geology/WaterFeatureMath.cs` | 1-world-and-plan | `H5` | Shapes of water regime features at the river centre, as erosion inputs |
| `Source/LivingLandscapes/Geology/WaterRegimes.cs` | 1-world-and-plan | `R4` | Picks the tile's water regime and its nudges on channel processes |
| `Source/LivingLandscapes/Geology/WatershedMath.cs` | 1-world-and-plan | `RW2` | Game-free world watershed rule linking river tiles downstream |
| `Source/LivingLandscapes/Geology/WorldAltitude.cs` | 1-world-and-plan | `H3` | Smooth altitude and temperature per world tile, once per world |
| `Source/LivingLandscapes/Geology/WorldAltitudeDef.cs` | 1-world-and-plan | `H3` | XML settings of the world altitude model |
| `Source/LivingLandscapes/Geology/WorldAltitudeMath.cs` | 1-world-and-plan | `H3` | Game-free smooth world altitude from hilliness and the sea |
| `Source/LivingLandscapes/Geology/WorldContext.cs` | 1-world-and-plan | `H4` | Tile facts for a map: elevation, ruggedness, slope, river entries and exit |
| `Source/LivingLandscapes/Geology/WorldDischarge.cs` | 2-model-and-rivers | `RW10` | Where each world river's water ends after the final routing |
| `Source/LivingLandscapes/Geology/WorldFlow.cs` | 1-world-and-plan | `R3` | World river flow per tile, recomputed with vanilla's methods, and which tile each tile drains to |
| `Source/LivingLandscapes/Geology/WorldWatershed.cs` | 1-world-and-plan | `RW2` | Adds tributary rivers to the world after its river step |
| `Source/LivingLandscapes/Geology/WorldWidthMath.cs` | 3-layers-ground-terrain | `RW16` | Measures a world river's actual width on the map, for checks |
| `Source/LivingLandscapes/Layers/AspectWorker.cs` | 3-layers-ground-terrain | `H12` | Layer: the direction each cell slopes down |
| `Source/LivingLandscapes/Layers/DebrisWorker.cs` | 3-layers-ground-terrain | `K12` | Layer: loose rock debris below steep ground |
| `Source/LivingLandscapes/Layers/DrainageWorkers.cs` | 3-layers-ground-terrain | `R12` | Layers: drainage area, spill depth, height above drainage, slope |
| `Source/LivingLandscapes/Layers/ElevationWorker.cs` | 4-plants-and-colony | `H17` | Layer: a stored copy of vanilla's elevation grid |
| `Source/LivingLandscapes/Layers/ErosionWorkers.cs` | 3-layers-ground-terrain | `S12` | Layers published from the model: erodibility, deposition, sea deposit, rock stage |
| `Source/LivingLandscapes/Layers/FeatureRegionWeightWorker.cs` | 1-world-and-plan | `H5` | Dev view layer: how strongly a feature region acts |
| `Source/LivingLandscapes/Layers/FeatureRegionWorker.cs` | 1-world-and-plan | `H5` | Dev view layer: which feature region covers each cell |
| `Source/LivingLandscapes/Layers/FitnessWorker.cs` | 4-plants-and-colony | `P18` | Dev view layer: how well one species would do per cell |
| `Source/LivingLandscapes/Layers/HeightWorker.cs` | 3-layers-ground-terrain | `H12` | Layer: walkable height, with steep ground stepped into terraces |
| `Source/LivingLandscapes/Layers/LandformWorker.cs` | 2-model-and-rivers | `Z7` | Layer: natural landform; runs the landscape model and map river step |
| `Source/LivingLandscapes/Layers/MoistureWorker.cs` | 4-plants-and-colony | `W17` | Layer: moisture the climate keeps in freely drained ground |
| `Source/LivingLandscapes/Layers/RockStrengthWorker.cs` | 3-layers-ground-terrain | `K12` | Layer: strength of the rock under each cell |
| `Source/LivingLandscapes/Layers/SedimentWorkers.cs` | 3-layers-ground-terrain | `S12` | Layers: river-laid sediment thickness and grain size |
| `Source/LivingLandscapes/Layers/ShadeWorker.cs` | 4-plants-and-colony | `C21` | Dev view layer: live canopy shade |
| `Source/LivingLandscapes/Layers/SoilDepthWorker.cs` | 3-layers-ground-terrain | `O12` | Layer: soil depth, deciding where bedrock is exposed |
| `Source/LivingLandscapes/Layers/StandAgeWorker.cs` | 4-plants-and-colony | `P17` | Layer: generated stand age from each biome's disturbance regime |
| `Source/LivingLandscapes/Layers/SunWorker.cs` | 4-plants-and-colony | `C17` | Layer: sunlight received by slope direction and steepness |
| `Source/LivingLandscapes/Layers/SurfaceWaterWorkers.cs` | 3-layers-ground-terrain | `L12` | Layers: surface water depth and flow from the carved channels |
| `Source/LivingLandscapes/Layers/WalkEffortWorker.cs` | 4-plants-and-colony | `T21` | Dev view layer: extra walking effort from slope |
| `Source/LivingLandscapes/Layers/WaterDistanceWorker.cs` | 4-plants-and-colony | `W17` | Layer: distance to the nearest water cell |
| `Source/LivingLandscapes/Layers/WaterField.cs` | 3-layers-ground-terrain | `W13` | Game-side door to the one combined wetness of ground |
| `Source/LivingLandscapes/Layers/WaterFieldMath.cs` | 3-layers-ground-terrain | `W13` | The one definition of how water sources combine |
| `Source/LivingLandscapes/Layers/WetnessWorker.cs` | 3-layers-ground-terrain | `W12` | Layer: wetness from upslope water and the water table |
| `Source/LivingLandscapes/LivingLandscapes.csproj` | 5-shared | `X6` | Build project for the mod's assembly |
| `Source/LivingLandscapes/LivingLandscapesMod.cs` | 1-world-and-plan | `Z1` | Entry point: loads settings, applies all Harmony patches, draws settings window |
| `Source/LivingLandscapes/Overlay/ContourTracer.cs` | 5-shared | `X4` | Traces contour lines through a layer's values |
| `Source/LivingLandscapes/Overlay/EnvironmentOverlay.cs` | 5-shared | `X4` | Draws toggled layers as colour fills, contours or arrows |
| `Source/LivingLandscapes/Overlay/FeatureTypeColours.cs` | 1-world-and-plan | `H5` | Builds colour stops for overlays showing feature types |
| `Source/LivingLandscapes/Overlay/LineMeshBuilder.cs` | 5-shared | `X4` | Bakes line segments into meshes for fast drawing |
| `Source/LivingLandscapes/Overlay/OverlayProperties.cs` | 5-shared | `X4` | Data classes for an overlay's colours, contours and icon |
| `Source/LivingLandscapes/Overlay/OverlayTextures.cs` | 5-shared | `X4` | Loads overlay toggle icons and textures |
| `Source/LivingLandscapes/Overlay/TopologyBandMath.cs` | 5-shared | `X4` | Fixed-height colour band arithmetic for the topology overlay |
| `Source/LivingLandscapes/Overlay/VectorFieldRenderer.cs` | 5-shared | `X4` | Bakes a direction layer into arrow meshes |
| `Source/LivingLandscapes/Overlay/WorldDrawLayer_Topology.cs` | 1-world-and-plan | `H3` | Draws the altitude overlay on the world map |
| `Source/LivingLandscapes/Patches/Patch_FireWatcher_LargeFireDangerPresent.cs` | 4-plants-and-colony | `C21` | Delays vanilla's fire-triggered rain by the owner's setting |
| `Source/LivingLandscapes/Patches/Patch_Fire_SpawnSetup.cs` | 4-plants-and-colony | `P21` | Fire resets a cell's stand age to zero |
| `Source/LivingLandscapes/Patches/Patch_GenStep_ElevationFertility_Generate.cs` | 3-layers-ground-terrain | `Z12` | After vanilla elevation: computes layers, classifies ground, overwrites vanilla grids |
| `Source/LivingLandscapes/Patches/Patch_GenStep_Plants.cs` | 4-plants-and-colony | `K19` | Around vanilla's plant pass: computes layers, seeds, then talus and scatter |
| `Source/LivingLandscapes/Patches/Patch_GenStep_RocksFromGrid_Generate.cs` | 3-layers-ground-terrain | `K15` | Spawns planned cliffs after vanilla places rock; plans talus |
| `Source/LivingLandscapes/Patches/Patch_GenTemperature_GetAverageTemperatureLabel.cs` | 1-world-and-plan | `C3` | World tile tab shows average temperature with the mod's altitude cooling |
| `Source/LivingLandscapes/Patches/Patch_GenTemperature_OffsetFromSeasonCycle.cs` | 1-world-and-plan | `C3` | Adds the mod's altitude cooling to every tile temperature |
| `Source/LivingLandscapes/Patches/Patch_GenTemperature_TryGetDirectAirTemperatureForCell.cs` | 4-plants-and-colony | `C21` | Adds the local climate offset to outdoor cell air temperature |
| `Source/LivingLandscapes/Patches/Patch_GenText_RandomSeedString.cs` | 5-shared | `X5` | Test runs: answers quicktest's seed request with the launch argument |
| `Source/LivingLandscapes/Patches/Patch_GlobalControls_TemperatureString.cs` | 4-plants-and-colony | `C21` | Temperature readout shows the cell's own local temperature |
| `Source/LivingLandscapes/Patches/Patch_GlowGrid_GroundGlowAt.cs` | 4-plants-and-colony | `C21` | Dims vanilla's ground light under tree crowns |
| `Source/LivingLandscapes/Patches/Patch_MapGenUtility_GetNaturalTerrainAt.cs` | 3-layers-ground-terrain | `T16` | Replaces vanilla's water, marsh, mud and rich soil choice with planned ground cover |
| `Source/LivingLandscapes/Patches/Patch_MapGenerator_GenerateContentsIntoMap.cs` | 3-layers-ground-terrain | `Z12` | Removes listed vanilla generation steps and logs the step list |
| `Source/LivingLandscapes/Patches/Patch_PathGrid_CalculatedCostAt.cs` | 4-plants-and-colony | `T21` | Adds thicket and landscape costs to path costs |
| `Source/LivingLandscapes/Patches/Patch_Pawn_PathFollower_CostToMoveIntoCell.cs` | 4-plants-and-colony | `T21` | Scales a pawn's step time by the slope climbed |
| `Source/LivingLandscapes/Patches/Patch_Plant_DeSpawn.cs` | 4-plants-and-colony | `P21` | Removes a departing plant from the ecology's grids |
| `Source/LivingLandscapes/Patches/Patch_Plant_DyingBecauseExposedToLight.cs` | 4-plants-and-colony | `P21` | Lets shade-tolerant fungi survive dim light |
| `Source/LivingLandscapes/Patches/Patch_Plant_Growth.cs` | 4-plants-and-colony | `P19` | Re-stamps a plant's shade when its growth is set directly |
| `Source/LivingLandscapes/Patches/Patch_Plant_GrowthRate.cs` | 4-plants-and-colony | `P21` | Wild plants grow faster on ground that suits them |
| `Source/LivingLandscapes/Patches/Patch_Plant_PlantCollected.cs` | 4-plants-and-colony | `P21` | Felling a tree resets the cell's stand age |
| `Source/LivingLandscapes/Patches/Patch_Plant_SpawnSetup.cs` | 4-plants-and-colony | `P19` | Adds a new plant to the ecology's grids |
| `Source/LivingLandscapes/Patches/Patch_Plant_TickLong.cs` | 4-plants-and-colony | `P21` | Re-stamps growing trees and thins crowded ones |
| `Source/LivingLandscapes/Patches/Patch_PlaySettings_DoPlaySettingsGlobalControls.cs` | 5-shared | `X4` | Adds one map toggle button per overlay layer |
| `Source/LivingLandscapes/Patches/Patch_RoomTempTracker_TempDiffFromOutdoorsAdjusted.cs` | 4-plants-and-colony | `C21` | Rooms exchange heat with the local outdoor temperature |
| `Source/LivingLandscapes/Patches/Patch_Root_Play_SetupForQuickTestPlay.cs` | 5-shared | `X5` | Test runs: fixes seed, tile, biome and mutators from launch arguments |
| `Source/LivingLandscapes/Patches/Patch_Settlement_CampGenerator.cs` | 5-shared | `X5` | Test runs: generates the start map as a caravan camp |
| `Source/LivingLandscapes/Patches/Patch_TileMutatorWorker_Coast_CoastTerrainAt.cs` | 3-layers-ground-terrain | `L16` | Stops vanilla painting beach sand over the mod's coast; decides shallow or deep sea by the wading law |
| `Source/LivingLandscapes/Patches/Patch_TileMutatorWorker_GeneratePostElevationFertility.cs` | 3-layers-ground-terrain | `T14` | Stops modelled tile mutators rewriting the elevation grid |
| `Source/LivingLandscapes/Patches/Patch_TileMutatorWorker_GeneratePostTerrain.cs` | 3-layers-ground-terrain | `L16` | Stops modelled tile mutators painting their own water |
| `Source/LivingLandscapes/Patches/Patch_TileMutatorWorker_Headwater_ProcessCell.cs` | 3-layers-ground-terrain | `RW16` | Stops vanilla painting its headwater lake on carved rivers |
| `Source/LivingLandscapes/Patches/Patch_TileMutatorWorker_River_GeneratePostFog.cs` | 4-plants-and-colony | `R20` | Writes the mod's stream flow again after vanilla's rebuild |
| `Source/LivingLandscapes/Patches/Patch_TileMutatorWorker_River_GenerateRiverGraph.cs` | 3-layers-ground-terrain | `RW16` | Makes vanilla's river graph follow the mod's carved channels |
| `Source/LivingLandscapes/Patches/Patch_TileMutatorWorker_River_GetDepth.cs` | 3-layers-ground-terrain | `RW16` | Vanilla's river depth map reads the carved water instead |
| `Source/LivingLandscapes/Patches/Patch_TileMutatorWorker_River_GetDisplacedPoint.cs` | 3-layers-ground-terrain | `RW16` | Stops vanilla adding its own meander to river segments |
| `Source/LivingLandscapes/Patches/Patch_TileMutatorWorker_River_RiverBankTerrainAt.cs` | 3-layers-ground-terrain | `RW16` | River banks come from ground rules, not vanilla's strip |
| `Source/LivingLandscapes/Patches/Patch_TileMutatorWorker_River_RiverTerrainAt.cs` | 3-layers-ground-terrain | `RW16` | Stops vanilla repainting water on carved rivers |
| `Source/LivingLandscapes/Patches/Patch_WITab_Terrain_ListGeometricDetails.cs` | 1-world-and-plan | `H3` | World tile tab shows the mod's altitude |
| `Source/LivingLandscapes/Patches/Patch_WITab_Terrain_ListMiscDetails.cs` | 5-shared | `X4` | Dev: shows world seed and copies replay launch arguments |
| `Source/LivingLandscapes/Patches/Patch_WaterInfo_SetTextures.cs` | 4-plants-and-colony | `R21` | Keeps water flow animation right with stacked-level map mods |
| `Source/LivingLandscapes/Patches/Patch_WildPlantSpawner_CalculateDistancesToNearbyClusters.cs` | 4-plants-and-colony | `P19` | Skips vanilla's costly cluster scan; ecology's grid replaces it |
| `Source/LivingLandscapes/Patches/Patch_WildPlantSpawner_CalculatePlantsWhichCanGrowAt.cs` | 4-plants-and-colony | `P19` | Removes species the ground does not suit from candidates |
| `Source/LivingLandscapes/Patches/Patch_WildPlantSpawner_CheckSpawnWildPlantAt.cs` | 4-plants-and-colony | `P19` | Spawn attempts succeed by how well plants do there |
| `Source/LivingLandscapes/Patches/Patch_WildPlantSpawner_GetCommonalityOfPlant.cs` | 4-plants-and-colony | `P19` | Scales plant commonality by vegetation layer for the biome |
| `Source/LivingLandscapes/Patches/Patch_WildPlantSpawner_PlantChoiceWeight.cs` | 4-plants-and-colony | `P19` | Reweights species choice by fitness, clustering and share |
| `Source/LivingLandscapes/Patches/Patch_WildPlantSpawner_SaturatedAt.cs` | 4-plants-and-colony | `P19` | Habitat's target occupancy decides when a cell is full |
| `Source/LivingLandscapes/Patches/Patch_WildPlantSpawner_SpawnPlant.cs` | 4-plants-and-colony | `P19` | Caps a generated tree's growth at its stand's age |
| `Source/LivingLandscapes/Patches/Patch_WildPlantSpawner_WildPlantSpawnerTick.cs` | 4-plants-and-colony | `P21` | Runs extra spawner ticks so regrowth keeps pace |
| `Source/LivingLandscapes/Patches/Patch_WorldGenStep_Mutators_AddMutatorsFromTile.cs` | 1-world-and-plan | `RW2` | Gives river mouths the delta feature from their tributaries |
| `Source/LivingLandscapes/Patches/Patch_WorldGenStep_Rivers_GenerateRivers.cs` | 1-world-and-plan | `RW2` | Runs the world watershed rule adding rivers after world river generation |
| `Source/LivingLandscapes/Patches/Patch_WorldGenerator_GenerateWorld.cs` | 5-shared | `X5` | Test runs: replaces quicktest's world settings from launch arguments |
| `Source/LivingLandscapes/Patches/Patch_WorldGenerator_SavedTestWorld.cs` | 5-shared | `X5` | Test runs: takes a stored world instead of making it, or stores the new one |
| `Source/LivingLandscapes/Principles.cs` | 5-shared | `X2` | The single home of every natural-law equation |
| `Source/LivingLandscapes/Settings/GenStepFilterDef.cs` | 3-layers-ground-terrain | `Z12` | Data class listing vanilla generation parts the mod leaves out |
| `Source/LivingLandscapes/Settings/LivingLandscapesSettings.cs` | 5-shared | `X1` | The player's saved mod options |
| `Source/LivingLandscapes/Settings/Tuning.cs` | 5-shared | `X1` | Player overrides of generation tuning values, found by reflection |
| `Source/LivingLandscapes/Settings/TuningPanel.cs` | 5-shared | `X1` | The tuning editor shown in mod settings |
