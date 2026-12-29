namespace EmailPinger.Core.Analysis;

/// <summary>
/// Verdict for one target compared with a control, following OONI's blocking/accessible table:
/// failure on the target but not on the control is a <see cref="Blocking"/> sign; failure on both is an expected failure
/// (e.g. server down); without a usable control the blocking value stays unknown (<c>null</c>).
/// </summary>
/// <param name="Blocking"><see cref="FailureClass.None"/> = no sign of blocking; null = cannot be decided.</param>
/// <param name="Accessible">Target worked in every sample; null = cannot be decided.</param>
public sealed record BlockingVerdict(FailureClass? Blocking, bool? Accessible);
