// @vitest-environment jsdom
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { isStepUpAuthFailure } from "../session.js";
import {
  createCrossTabSessionBus,
  createPrivilegedIdleMonitor,
  DEFAULT_PRIVILEGED_IDLE_TIMEOUT_MS,
  WORKSPACE_SESSION_CHANNEL,
  WORKSPACE_SESSION_STORAGE_KEY,
} from "../src/utils/sessionControls.js";

describe("packages/ui/session — Cross-tab convergence bus & privileged idle monitor", () => {
  beforeEach(() => {
    window.localStorage.clear();
    vi.useFakeTimers();
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.unstubAllGlobals();
  });

  it("exposes host-namespaced workspace channel and 15-minute privileged idle default", () => {
    expect(DEFAULT_PRIVILEGED_IDLE_TIMEOUT_MS).toBe(15 * 60 * 1000);
    expect(WORKSPACE_SESSION_CHANNEL).toBe("cadence-workspace-session");
    expect(WORKSPACE_SESSION_STORAGE_KEY).toBe(
      "cadence-workspace-session:event"
    );
  });

  it("propagates strictly token-free events over BroadcastChannel and ignores self-originated echoes", () => {
    const channels = [];
    class FakeBroadcastChannel {
      constructor(name) {
        this.name = name;
        this.listeners = new Set();
        channels.push(this);
      }
      addEventListener(type, fn) {
        if (type === "message") this.listeners.add(fn);
      }
      removeEventListener(type, fn) {
        if (type === "message") this.listeners.delete(fn);
      }
      postMessage(data) {
        for (const ch of channels) {
          if (ch !== this && ch.name === this.name) {
            if (typeof ch.onmessage === "function") {
              ch.onmessage({ data });
            }
            for (const fn of ch.listeners) {
              fn({ data });
            }
          }
        }
      }
      close() {
        this.listeners.clear();
      }
    }
    vi.stubGlobal("BroadcastChannel", FakeBroadcastChannel);

    const receivedA = [];
    const receivedB = [];
    const receivedPortal = [];

    const busA = createCrossTabSessionBus({
      channelName: WORKSPACE_SESSION_CHANNEL,
      storageKey: WORKSPACE_SESSION_STORAGE_KEY,
      tabId: "tab-a",
    });
    const busB = createCrossTabSessionBus({
      channelName: WORKSPACE_SESSION_CHANNEL,
      storageKey: WORKSPACE_SESSION_STORAGE_KEY,
      tabId: "tab-b",
    });
    // Subject portal namespace stays physically isolated
    const busPortal = createCrossTabSessionBus({
      channelName: "cadence-subject-portal-session",
      storageKey: "cadence-subject-portal-session:event",
      tabId: "tab-portal",
    });

    busA.start();
    busB.start();
    busPortal.start();
    busA.subscribe((evt) => receivedA.push(evt));
    busB.subscribe((evt) => receivedB.push(evt));
    busPortal.subscribe((evt) => receivedPortal.push(evt));

    const envelope = busA.broadcast({
      type: "logout",
      reason: "manual-signout",
    });
    expect(Object.keys(envelope).sort()).toEqual([
      "originTabId",
      "reason",
      "timestampUtc",
      "type",
    ]);
    expect(envelope).not.toHaveProperty("token");
    expect(envelope).not.toHaveProperty("accessToken");
    expect(envelope).not.toHaveProperty("refreshToken");

    expect(receivedA).toHaveLength(0);
    expect(receivedB).toHaveLength(1);
    expect(receivedB[0]).toMatchObject({
      type: "logout",
      reason: "manual-signout",
      originTabId: "tab-a",
    });
    expect(receivedPortal).toHaveLength(0);
    expect(
      window.localStorage.getItem(WORKSPACE_SESSION_STORAGE_KEY)
    ).toBeNull();

    busA.dispose();
    busB.dispose();
    busPortal.dispose();
  });

  it("falls back to localStorage storage events when BroadcastChannel is unavailable and deduplicates", () => {
    vi.stubGlobal("BroadcastChannel", undefined);
    const received = [];
    const bus = createCrossTabSessionBus({
      channelName: WORKSPACE_SESSION_CHANNEL,
      storageKey: WORKSPACE_SESSION_STORAGE_KEY,
      tabId: "tab-receiver",
    });
    bus.start();
    bus.subscribe((evt) => received.push(evt));

    const payload = JSON.stringify({
      type: "revoked",
      reason: "K.Authority.Revoked",
      originTabId: "tab-other",
      timestampUtc: "2026-12-30T12:00:00.000Z",
    });

    window.dispatchEvent(
      new StorageEvent("storage", {
        key: WORKSPACE_SESSION_STORAGE_KEY,
        newValue: payload,
      })
    );
    // Duplicate delivery of the exact same envelope is ignored
    window.dispatchEvent(
      new StorageEvent("storage", {
        key: WORKSPACE_SESSION_STORAGE_KEY,
        newValue: payload,
      })
    );
    // Unrelated storage key is ignored
    window.dispatchEvent(
      new StorageEvent("storage", {
        key: "cadence-subject-portal-session:event",
        newValue: payload,
      })
    );

    expect(received).toHaveLength(1);
    expect(received[0]).toMatchObject({
      type: "revoked",
      reason: "K.Authority.Revoked",
      originTabId: "tab-other",
    });

    bus.dispose();
  });

  it("fires onIdle after 15 minutes of inactivity and resets timer on user interaction", () => {
    const onIdle = vi.fn();
    const monitor = createPrivilegedIdleMonitor({
      timeoutMs: DEFAULT_PRIVILEGED_IDLE_TIMEOUT_MS,
      onIdle,
    });

    monitor.start();
    vi.advanceTimersByTime(14 * 60 * 1000);
    expect(onIdle).not.toHaveBeenCalled();

    // User activity resets the 15-minute window
    window.dispatchEvent(new Event("keydown"));
    vi.advanceTimersByTime(14 * 60 * 1000);
    expect(onIdle).not.toHaveBeenCalled();

    vi.advanceTimersByTime(60 * 1000);
    expect(onIdle).toHaveBeenCalledTimes(1);

    monitor.stop();
  });

  it("recognizes Part 11 step-up MFA failure codes as step-up auth failures", () => {
    expect(
      isStepUpAuthFailure("/api/v1/auth/signature-verification", 403, {
        error: "SIGNATURE_MFA_REQUIRED",
      })
    ).toBe(true);
    expect(
      isStepUpAuthFailure("/api/v1/auth/signature-verification", 401, {
        code: "SIGNATURE_STEPUP_STALE",
      })
    ).toBe(true);
  });
});
