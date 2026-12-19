using System.Collections.Immutable;
using Universe.Core;

namespace Universe.Generation;

public readonly record struct PlanetaryPrecursor(StableId Id, int Ordinal,
    double OrbitM, double FormationOrbitM, double CoreKg, double IceKg, double EnvelopeKg,
    double BirthSeconds, double IsolationKg, double? CriticalTimeSeconds, double EnvelopeTargetKg);

public readonly record struct FormationCriticalEvent(double TimeSeconds, double GasRemainingFraction);

public enum FormationEncounterKind { Merge, Ejection }

public readonly record struct FormationEncounter(FormationEncounterKind Kind, int IncomingOrdinal,
    int NeighborOrdinal, int SurvivorOrdinal, double LostSolidKg, double LostGasKg);

public readonly record struct FormationEscape(int Ordinal, double LostGasKg);

public readonly record struct FormationMassBudget(double UnallocatedKg, double InitialPoolKg,
    double RemainingPoolKg, double AccretedKg, double BelowMinimumKg, double DynamicalLossKg,
    double PoolDecayKg);

public sealed record FormationSimulationResult(DiskFormationState Disk, StellarBirth FormationHost,
    ImmutableArray<PlanetaryPrecursor> Precursors, ImmutableArray<DiskZone> Zones, int InitialCount,
    ImmutableArray<FormationCriticalEvent> CriticalEvents, ImmutableArray<FormationEncounter> Encounters,
    ImmutableArray<FormationEscape> Escapes, int Merged, int Ejected, double LostSolidKg,
    double LostGasKg, double EscapedGasKg,
    FormationMassBudget SolidBudget, FormationMassBudget GasBudget, LegacyMulberry32V1 Continuation)
{
    public int Rejected => Merged + Ejected;
    public int CriticalCount => CriticalEvents.Length;
}

internal enum FormationPhase { Nucleation, Isolation, Growth, Migration }

internal sealed record FormationCheckpoint(FormationPhase Phase, int CompletedSteps,
    ImmutableArray<PlanetaryPrecursor> Precursors, ImmutableArray<DiskZone> Zones,
    ImmutableArray<FormationCriticalEvent> CriticalEvents, LegacyMulberry32V1 Continuation);
