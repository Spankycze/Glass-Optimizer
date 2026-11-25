namespace SpankyhoOptimizer.Services;

// Presence is not usage. A disconnected adapter or an installed spooler is
// evidence for observation, never by itself permission to disable a feature.
public enum AiOptionalFeatureUsage { Unknown, InUse, CandidateForObservation }
