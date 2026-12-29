  namespace Arena.Desktop.Models;

  public enum VisualEffectKind
  {
      HitFlash,
      StrikeLine,
      DeathBurst,
      SpawnPulse,
      RespawnPulse,
      LanceBeam,
      Sweep,
      Blast,
      ShieldReflect
  }

  public sealed record TransientVisualEffect(
      VisualEffectKind Kind,
      int X,
      int Y,
      DateTime CreatedUtc,
      int DurationMs,
      int TargetX = 0,
      int TargetY = 0,
      int Radius = 0
      
      );