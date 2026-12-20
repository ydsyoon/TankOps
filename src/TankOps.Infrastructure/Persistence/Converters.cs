using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using TankOps.Domain.Common;

namespace TankOps.Infrastructure.Persistence;

internal sealed class StandardVolumeConverter() : ValueConverter<StandardVolume, decimal>(
    v => v.Liters, v => StandardVolume.FromLiters(v));

internal sealed class MassConverter() : ValueConverter<Mass, decimal>(
    v => v.Kilograms, v => Mass.FromKilograms(v));

internal sealed class ObservedVolumeConverter() : ValueConverter<ObservedVolume, decimal>(
    v => v.Liters, v => new ObservedVolume(v));
