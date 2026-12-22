import type { StudioState } from "./bridge";

export type SheetKind = "guide" | "news" | "star";
export type WelcomeKind = "none" | "onboarding" | "whatsNew";

/**
 * Pure state machine for the one-time second-launch GitHub Star reminder.
 * Never shows on launch 1, never overlaps onboarding or release notes,
 * and never reappears after starring, choosing "Maybe later", or dismissing.
 */
export function shouldShowStarPrompt(
  state: StudioState | null | undefined,
  activeSheet: SheetKind | undefined,
  dismissedInSession: boolean,
): boolean {
  if (!state || activeSheet !== undefined || dismissedInSession) return false;
  const launchCount = state.launchCount ?? 0;
  return (
    state.onboardingCompleted === true &&
    launchCount >= 2 &&
    state.starPromptDismissed !== true &&
    state.starClicked !== true
  );
}

/** Resolves which modal (if any) should open right after Studio reports ready. */
export function resolveInitialSheet(
  welcome: WelcomeKind,
  state: StudioState | null | undefined,
  dismissedInSession: boolean,
): SheetKind | undefined {
  if (welcome === "onboarding") return "guide";
  if (welcome === "whatsNew") return "news";
  return shouldShowStarPrompt(state, undefined, dismissedInSession) ? "star" : undefined;
}

/** Resolves whether the Star prompt should follow once the release notes sheet is closed. */
export function resolveSheetAfterNewsClose(
  state: StudioState | null | undefined,
  dismissedInSession: boolean,
): SheetKind | undefined {
  return shouldShowStarPrompt(state, undefined, dismissedInSession) ? "star" : undefined;
}

export function applyStarDismiss(state: StudioState | null | undefined): StudioState {
  return {
    onboardingCompleted: state?.onboardingCompleted ?? false,
    lastSeenVersion: state?.lastSeenVersion ?? null,
    launchCount: state?.launchCount ?? 0,
    starPromptDismissed: true,
    starClicked: state?.starClicked ?? false,
  };
}

export function applyStarClick(state: StudioState | null | undefined): StudioState {
  return {
    onboardingCompleted: state?.onboardingCompleted ?? false,
    lastSeenVersion: state?.lastSeenVersion ?? null,
    launchCount: state?.launchCount ?? 0,
    starPromptDismissed: true,
    starClicked: true,
  };
}
