import { useEffect, useMemo, useRef, useState, type FormEvent } from "react";
import { playNewItemChime } from "../../audioAlerts";
import { Button, ModalDialog, StateMessage, TextField, ValidationSummary } from "../../design-system";
import { businessDayStart, formatClockTime, formatDecimal, formatGigabytes, formatClockMinutes, formatShortDateTime } from "../../format";
import { commonActions, kitchenReprintText, stateText } from "../../strings";
import {
  healthSnapshotStaleMessage,
  healthSnapshotStaleText,
  healthStatusLabel,
  isHealthSnapshotStale,
  itemStatusLabels,
  type KitchenBackup,
  type KitchenHealthSnapshot,
  type KitchenPerformanceReport,
  type KitchenPrinter,
  type KitchenPrinterInput,
  type KitchenPrinterProfile,
  type KitchenTicket,
  type KitchenPrintJob,
  type KitchenTicketItem,
  type KitchenUnknownDelivery,
  printerErrorText,
  printerInputError,
  printerProfileLabels,
  printJobStatusLabels,
  unconfirmedDeliveryText,
  type KitchenWorkspaceProps,
} from "./models";
import { KitchenOperationsApiError } from "./kitchenApi";
import "./kitchen-operations.css";

type Feedback = { tone: "success" | "error" | "conflict"; message: string } | null;
type AgeTone = "ok" | "warn" | "crit";
type Density = "auto" | "sparse" | "dense";

// V1-KDS-001: an open ticket/item count at or above the deployment's
// dense-mode threshold (kitchen.dense_mode_threshold, V1-KIT-013/V1-KDS-006
// — data.denseModeThreshold, default 9) makes the board switch to dense
// mode on its own (fewer secondary details, so the screen itself doesn't
// turn into a "white-out" rail during a rush). Kitchen staff can always
// override with the density toggle; the override holds until the next new
// ticket arrives, then the automatic evaluation runs again fresh.
// Matches KitchenPrintDispatchHostedService's own 5s dispatch rhythm closely
// enough that a ticket someone else advances shows up here without a manual
// refresh, without hammering the API every tick.
const POLL_INTERVAL_MS = 8_000;
const STAGES = ["Queued", "Preparing", "Ready", "Served"] as const;

// V1-RMD-384 (module-by-module UI audit round 2, P1/P2 - competitor comparison/field
// reality): every real commercial KDS (Toast KDS, QSR Automations, Fresh KDS) sounds an
// audible alert the moment a new ticket lands - kitchen staff have their hands full and their
// backs to the screen most of a shift, unlike a cashier who is always looking at their own
// register. This board had a silent 8s poll and nothing else; a new ticket only got noticed
// whenever someone next happened to glance at the rail. See audioAlerts.ts's own doc comment
// for why this is synthesized rather than shipping an audio asset.
// V1-KIT-009/V1-KDS-003: mirrors KitchenTicketItem.UndoWindow (10s) — the
// backend is the actual authority (a request past this shows a normal error
// like any other), this is only how long the affordance stays visible so
// kitchen staff isn't shown a button that would just fail.
const UNDO_WINDOW_MS = 10_000;

const DEFAULT_TARGET_PREP_MINUTES = 15;
const CRITICAL_TARGET_MULTIPLIER = 5 / 3;

function elapsedMinutesSince(iso: string, now: number): number {
  const started = Date.parse(iso);
  if (!Number.isFinite(started)) return 0;
  return Math.max(0, Math.floor((now - started) / 60_000));
}

function ageTone(minutes: number, targetMinutes: number): AgeTone {
  const target = targetMinutes > 0 ? targetMinutes : DEFAULT_TARGET_PREP_MINUTES;
  if (minutes >= target * CRITICAL_TARGET_MULTIPLIER) return "crit";
  if (minutes >= target) return "warn";
  return "ok";
}

function ageLabel(minutes: number): string {
  if (minutes < 60) return `${minutes} dk`;
  return `${Math.floor(minutes / 60)} sa ${minutes % 60} dk`;
}

const healthRank: Record<KitchenHealthSnapshot["databaseStatus"], number> = { Healthy: 0, Degraded: 1, Unhealthy: 2 };

function worstHealth(health: KitchenHealthSnapshot | null): KitchenHealthSnapshot["databaseStatus"] | null {
  if (!health) return null;
  return [health.databaseStatus, health.diskStatus, health.lastBackupStatus].reduce((worst, current) =>
    healthRank[current] > healthRank[worst] ? current : worst);
}

// V1-RMD-214: found by an independent audit (2026-09-16) to never actually
// fire - it tested error.message against an English regex, but the
// backend's message is always Turkish, and every call site's own
// `error instanceof ApiError` fallback checked an unrelated class
// imported from "../../api" instead of this feature's real
// KitchenOperationsApiError (kitchenApi.ts). A real 409 conflict fell
// through to the same generic static message as every other error, and
// the caller kept acting on a stale card. The backend's own 409 codes
// (CONCURRENT_MODIFICATION, DOMAIN_CONFLICT, DUPLICATE_RESOURCE,
// RESOURCE_IN_USE - KitchenOperationsEndpoints.cs's exception map) all
// mean the same thing to this screen: the card the user is looking at
// is stale.
function isConflict(error: unknown) {
  return error instanceof KitchenOperationsApiError && error.status === 409;
}

function compactId(value: string) {
  return value.length > 10 ? value.slice(0, 8) : value;
}

// V1-KDS-007: groups by the real table (V1-KIT-012's tableId) when the
// order has one — two separate rounds sent to the same table (two
// different orderIds) now land on one card, matching how the floor
// actually thinks about "what's happening at table 7". A table-less
// order (takeaway/bar tab, V1-KDS-005) has nothing to merge on, so it
// keeps grouping by its own orderId — the same behavior this replaces
// had for every ticket, before V1-KIT-012 gave real orders a table at all.
/** The options of a ticket item one by one; the joined string is split at its commas only when the server sent no list. */
function optionsOf(item: KitchenTicketItem): string[] {
  return (item.modifierNames ?? (item.modifiers ?? "").split(",")).map((option) => option.trim()).filter(Boolean);
}

function groupByTable(tickets: readonly KitchenTicket[]): { groupKey: string; tickets: KitchenTicket[] }[] {
  const order: string[] = [];
  const byKey = new Map<string, KitchenTicket[]>();
  for (const ticket of tickets) {
    const key = ticket.tableId ?? ticket.orderId;
    const existing = byKey.get(key);
    if (existing) existing.push(ticket);
    else { byKey.set(key, [ticket]); order.push(key); }
  }
  return order.map((groupKey) => ({ groupKey, tickets: byKey.get(groupKey)! }));
}

export function KitchenOperationsWorkspace({
  state,
  stationId,
  data,
  canAdvance,
  canOperate,
  canManageReprints,
  canManageRouting,
  canSuspendAvailability,
  canViewReports,
  onRefresh,
  onTransitionItem,
  onUndoItem,
  onTransitionTicket,
  onApproveReprint,
  onRejectReprint,
  onCreateCategoryRoute,
  onSavePrinter,
  onSuspendProductAvailability,
  onLoadPerformanceReport,
  errorMessage: suppliedError,
  lastUpdated,
}: KitchenWorkspaceProps) {
  const [busyKey, setBusyKey] = useState<string | null>(null);
  const [feedback, setFeedback] = useState<Feedback>(null);
  const [selectedDelivery, setSelectedDelivery] = useState<KitchenUnknownDelivery | null>(null);
  const [decision, setDecision] = useState<"approve" | "reject" | null>(null);
  const [reason, setReason] = useState("");
  const [formErrors, setFormErrors] = useState<string[]>([]);
  const [now, setNow] = useState(() => Date.now());
  const [densityOverride, setDensityOverride] = useState<Density>("auto");
  const [cancelTarget, setCancelTarget] = useState<readonly KitchenTicket[] | null>(null);
  const [cancelReason, setCancelReason] = useState("");
  const [suspendPromptOpen, setSuspendPromptOpen] = useState(false);
  const [suspendProductId, setSuspendProductId] = useState("");
  const [viewMode, setViewMode] = useState<"expo" | "allday" | "report">("expo");
  const [report, setReport] = useState<KitchenPerformanceReport | null>(null);
  const [reportState, setReportState] = useState<"idle" | "loading" | "error">("idle");

  // V1-KDS-003: ticks every second (not 15s like before undo existed) so the
  // undo affordance's countdown and disappearance track the backend's real
  // 10s window closely — the age/timer displays are just as accurate this
  // way, not a regression.
  useEffect(() => {
    const timer = setInterval(() => setNow(Date.now()), 1_000);
    return () => clearInterval(timer);
  }, []);

  // Auto-refresh (the comparison report's own CRIT finding) — only polls
  // while the screen is ready/empty, never hammers the server on an
  // error/auth state.
  useEffect(() => {
    if (state !== "ready" && state !== "empty") return;
    const timer = setInterval(() => { void onRefresh(); }, POLL_INTERVAL_MS);
    return () => clearInterval(timer);
  }, [state, onRefresh]);

  // A manually chosen density resets whenever the ticket count changes (a
  // ticket arrived or left) — the automatic evaluation starts fresh again.
  useEffect(() => { setDensityOverride("auto"); }, [data.tickets.length]);

  // V1-RMD-384: sounds a chime the moment a ticket this board has never seen before appears -
  // whether from this component's own 8s poll or the very first load reflects tickets that were
  // ALREADY queued before this screen opened (a shift starting mid-rush), which must never chime
  // for every one of them at once; only a genuinely NEW arrival after that first render does.
  const knownTicketIdsRef = useRef<Set<string> | null>(null);
  useEffect(() => {
    const currentIds = new Set(data.tickets.map((ticket) => ticket.id));
    if (knownTicketIdsRef.current === null) {
      knownTicketIdsRef.current = currentIds;
      return;
    }
    const hasNewTicket = data.tickets.some((ticket) => !knownTicketIdsRef.current!.has(ticket.id));
    knownTicketIdsRef.current = currentIds;
    if (hasNewTicket) playNewItemChime();
  }, [data.tickets]);

  // V1-KIT-014/V1-KDS-009: fetched on demand, only when the report view is
  // actually opened — not part of the workspace's own polling load(), a
  // manager checking this a few times a shift does not need it refreshed
  // every 8s like the board does. Window: the Istanbul business day so far.
  useEffect(() => {
    if (viewMode !== "report" || !onLoadPerformanceReport) return;
    let cancelled = false;
    setReportState("loading");
    const nowDate = new Date();
    const from = businessDayStart(nowDate);
    const to = nowDate.toISOString();
    onLoadPerformanceReport(from, to).then(
      (result) => { if (!cancelled) { setReport(result); setReportState("idle"); } },
      () => { if (!cancelled) setReportState("error"); },
    );
    return () => { cancelled = true; };
  }, [viewMode, onLoadPerformanceReport]);

  // With live sync on, the server also sends Ready tickets that still wait to be served; they sit in their own section.
  const activeTickets = useMemo(() => data.tickets.filter((ticket) => ticket.status !== "Ready"), [data.tickets]);
  const readyTickets = useMemo(() => data.tickets.filter((ticket) => ticket.status === "Ready"), [data.tickets]);
  const openItemCount = useMemo(
    () => activeTickets.reduce((sum, ticket) => sum + ticket.items.filter((item) => item.status !== "Cancelled" && item.status !== "Served").length, 0),
    [activeTickets],
  );
  const autoDense = openItemCount >= data.denseModeThreshold;
  const density: Density = densityOverride === "auto" ? (autoDense ? "dense" : "sparse") : densityOverride;
  const isDense = density === "dense";

  const orderGroups = useMemo(() => groupByTable(activeTickets), [activeTickets]);
  const readyGroups = useMemo(() => groupByTable(readyTickets), [readyTickets]);
  const overallHealth = worstHealth(data.health);

  // V1-KDS-002: the Goal's own scope - products from open tickets, not
  // every product in the catalog. A distinct product can appear on several
  // tickets/items; only the name is needed once each.
  // V1-KDS-008: Toast's own All Day View - active items totaled by product
  // so a high-volume station doesn't need to count tickets by hand. Same
  // "still to be made" filter as openItemCount (Cancelled/Served excluded).
  // Real lesson from Toast's own shipped bug (research doc, 2026-09-14):
  // a Held item must never inflate this total, once ALKAROS's own status
  // enum ever grows one - this filter is the one place that exclusion
  // belongs, so it isn't forgotten when that day comes.
  // V1-RMD-1190: batch prep must not merge an item with a note with a plain one, so
  // a combination is product + sorted options + note (option order is not part
  // of the identity). V1-RMD-1191: combinations sit under one product header that
  // carries the product total; ties break by name so the order never depends on
  // which ticket arrived first.
  const allDayGroups = useMemo(() => {
    type Combo = { options: string; note: string; quantity: number };
    const products = new Map<string, { productName: string; quantity: number; combos: Map<string, Combo> }>();
    for (const ticket of activeTickets) {
      for (const item of ticket.items) {
        if (item.status === "Cancelled" || item.status === "Served" || item.isHeld) continue;
        const options = optionsOf(item).sort((a, b) => a.localeCompare(b, "tr")).join(", ");
        const note = (item.notes ?? "").trim().replace(/\s+/g, " ");
        const product = products.get(item.productId) ?? { productName: item.productName, quantity: 0, combos: new Map<string, Combo>() };
        products.set(item.productId, product);
        product.quantity += item.quantity;
        const key = JSON.stringify([options, note]);
        const combo = product.combos.get(key);
        if (combo) combo.quantity += item.quantity;
        else product.combos.set(key, { options, note, quantity: item.quantity });
      }
    }
    const tr = (a: string, b: string) => a.localeCompare(b, "tr");
    return [...products].map(([productId, product]) => ({
      productId,
      productName: product.productName,
      quantity: product.quantity,
      combos: [...product.combos.values()].sort((a, b) => b.quantity - a.quantity || tr(a.options, b.options) || tr(a.note, b.note)),
    })).sort((a, b) => b.quantity - a.quantity || tr(a.productName, b.productName) || tr(a.productId, b.productId));
  }, [activeTickets]);

  const openProducts = useMemo(() => {
    const seen = new Map<string, string>();
    for (const ticket of activeTickets)
      for (const item of ticket.items)
        if (item.status !== "Cancelled" && !seen.has(item.productId)) seen.set(item.productId, item.productName);
    return Array.from(seen, ([productId, productName]) => ({ productId, productName }));
  }, [activeTickets]);

  const renderGroup = (group: { groupKey: string; tickets: KitchenTicket[] }) => <OrderGroupCard
    key={group.groupKey}
    groupKey={group.groupKey}
    tickets={group.tickets}
    now={now}
    canAdvance={canAdvance}
    canOperate={canOperate}
    busyKey={busyKey}
    onItemTransition={executeItemTransition}
    onUndoItem={onUndoItem ? executeUndoItem : undefined}
    onCancel={openCancelPrompt}
  />;

  const executeItemTransition = async (ticket: KitchenTicket, item: KitchenTicketItem, target: KitchenTicketItem["status"]) => {
    if (!onTransitionItem) return;
    const key = `item:${item.id}`;
    setBusyKey(key);
    setFeedback(null);
    try {
      await onTransitionItem(ticket, item, target);
      setFeedback({ tone: "success", message: `${item.productName} → ${itemStatusLabels[target]}.` });
    } catch (error) {
      setFeedback({ tone: isConflict(error) ? "conflict" : "error", message: isConflict(error) ? "Mutfak verisi değişti. Güncel kartı alın; işlem tekrarlanmadı." : error instanceof KitchenOperationsApiError ? error.message : "Ürün durumu güncellenemedi." });
    } finally {
      setBusyKey(null);
    }
  };

  const executeUndoItem = async (ticket: KitchenTicket, item: KitchenTicketItem) => {
    if (!onUndoItem) return;
    const key = `undo:${item.id}`;
    setBusyKey(key);
    setFeedback(null);
    try {
      await onUndoItem(ticket, item);
      setFeedback({ tone: "success", message: `${item.productName} geri alındı.` });
    } catch (error) {
      setFeedback({ tone: isConflict(error) ? "conflict" : "error", message: isConflict(error) ? "Geri alma penceresi kapandı veya kart değişti. Güncel kartı alın." : error instanceof KitchenOperationsApiError ? error.message : "Geri alınamadı." });
    } finally {
      setBusyKey(null);
    }
  };

  const openCancelPrompt = (tickets: readonly KitchenTicket[]) => {
    setCancelTarget(tickets);
    setCancelReason("");
    setFormErrors([]);
  };

  // V1-RMD-218: found by an independent audit (2026-09-16) - a table
  // merging two orders sent to different stations (V1-KDS-007) showed one
  // "Sorun bildir / iptal et" button for the whole card, but it only ever
  // cancelled tickets[0]; the other station's ticket kept preparing while
  // staff believed the whole table order was cancelled. Cancels every
  // still-cancellable ticket in the group now, one request per ticket
  // (each carries its own rowVersion/expectedRowVersion, so this can't be
  // a single batched call) - a partial failure still cancels what it can
  // and reports exactly which tickets did not go through.
  const submitCancel = async (event: FormEvent) => {
    event.preventDefault();
    if (!cancelTarget || !onTransitionTicket) return;
    if (!cancelReason.trim()) {
      setFormErrors(["Sorun/iptal gerekçesi gerekli."]);
      return;
    }
    const targets = cancelTarget.filter((ticket) => ticket.status !== "Cancelled");
    const key = `cancel-group:${targets.map((ticket) => ticket.id).join(",")}`;
    setBusyKey(key);
    setFormErrors([]);
    const failed: string[] = [];
    let lastError: unknown = null;
    for (const ticket of targets) {
      try {
        await onTransitionTicket(ticket, "Cancelled", cancelReason.trim());
      } catch (error) {
        failed.push(ticket.ticketNumber);
        lastError = error;
      }
    }
    if (failed.length === 0) {
      setFeedback({
        tone: "success",
        message: targets.length === 1
          ? `${targets[0].ticketNumber} iptal edildi.`
          : `${targets.map((ticket) => ticket.ticketNumber).join(", ")} iptal edildi.`,
      });
      setCancelTarget(null);
    } else {
      const error = lastError;
      setFeedback({
        tone: isConflict(error) ? "conflict" : "error",
        message: isConflict(error)
          ? `Ticket değişti; listeyi yenileyin. İptal edilemeyen: ${failed.join(", ")}.`
          : `İptal edilemedi: ${failed.join(", ")}.`,
      });
    }
    setBusyKey(null);
  };

  const openSuspendPrompt = () => {
    setSuspendProductId("");
    setFormErrors([]);
    setSuspendPromptOpen(true);
  };

  const submitSuspend = async (event: FormEvent) => {
    event.preventDefault();
    if (!onSuspendProductAvailability) return;
    if (!suspendProductId) {
      setFormErrors(["Bir ürün seçin."]);
      return;
    }
    const product = openProducts.find((candidate) => candidate.productId === suspendProductId);
    const key = `suspend:${suspendProductId}`;
    setBusyKey(key);
    setFormErrors([]);
    try {
      const result = await onSuspendProductAvailability(suspendProductId);
      setFeedback({
        tone: "success",
        message: result.planConflict
          ? `${product?.productName ?? "Ürün"} tükendi olarak işaretlendi; plana aykırı olduğu için yöneticiye bildirim kaydı düşüldü.`
          : `${product?.productName ?? "Ürün"} tükendi olarak işaretlendi.`,
      });
      setSuspendPromptOpen(false);
    } catch (error) {
      setFeedback({ tone: isConflict(error) ? "conflict" : "error", message: isConflict(error) ? "Ürün başka bir işlemle değişti; tekrar deneyin." : error instanceof KitchenOperationsApiError ? error.message : "Ürün tükendi olarak işaretlenemedi." });
    } finally {
      setBusyKey(null);
    }
  };

  const openDecision = (delivery: KitchenUnknownDelivery, nextDecision: "approve" | "reject") => {
    setSelectedDelivery(delivery);
    setDecision(nextDecision);
    setReason("");
    setFormErrors([]);
    setFeedback(null);
  };

  const submitDecision = async (event: FormEvent) => {
    event.preventDefault();
    if (!selectedDelivery || !decision) return;
    if (!reason.trim()) {
      setFormErrors([kitchenReprintText.reasonRequired]);
      return;
    }
    const callback = decision === "approve" ? onApproveReprint : onRejectReprint;
    if (!callback) {
      setFormErrors(["Bu işlem için süpervizör yetkisi gerekli."]);
      return;
    }
    const key = `delivery:${selectedDelivery.id}`;
    setBusyKey(key);
    setFormErrors([]);
    try {
      await callback(selectedDelivery, reason.trim());
      setDecision(null);
      setSelectedDelivery(null);
      setFeedback({ tone: "success", message: decision === "approve" ? "Yeniden yazdırma onaylandı; fiziksel gönderim ayrı bir arka plan işlemi tarafından yapılacak." : "Yeniden yazdırma reddedildi." });
    } catch (error) {
      setFeedback({ tone: isConflict(error) ? "conflict" : "error", message: isConflict(error) ? "Kayıt değişti; listeyi yenileyin." : error instanceof KitchenOperationsApiError ? error.message : "Yeniden yazdırma kararı kaydedilemedi." });
    } finally {
      setBusyKey(null);
    }
  };

  if (state === "loading" || state === "busy") {
    return <div className="kitchen-workspace kitchen-workspace--state" aria-busy="true"><StateMessage tone="info" title={state === "busy" ? "Mutfak güncelleniyor" : "Mutfak yükleniyor"}><p>Mutfak istasyonu için ticket, yazıcı ve operasyon durumu alınıyor…</p></StateMessage></div>;
  }
  if (state === "unauthorized") {
    return <div className="kitchen-workspace kitchen-workspace--state"><StateMessage tone="unauthorized" title="Kasiyer oturumu gerekli"><p>Mutfak çalışma alanını görmek için terminal oturumunu yenileyin.</p></StateMessage></div>;
  }
  if (state === "offline") {
    return <div className="kitchen-workspace kitchen-workspace--state"><StateMessage tone="offline" title={stateText.offlineTitle}><p>Eski ticket veya sağlık verisiyle işlem yapılmıyor.</p><Button data-telemetry-id="b.kitchen-operations.kitchenoperationsworkspace.1" onClick={onRefresh}>{commonActions.retry}</Button></StateMessage></div>;
  }
  if (state === "error") {
    return <div className="kitchen-workspace kitchen-workspace--state"><StateMessage tone="error" title="Mutfak verisi alınamadı"><p>{suppliedError ?? stateText.unexpectedError}</p><Button data-telemetry-id="b.kitchen-operations.kitchenoperationsworkspace.2" onClick={onRefresh}>{commonActions.reload}</Button></StateMessage></div>;
  }
  if (state === "stale" || state === "conflict") {
    return <div className="kitchen-workspace kitchen-workspace--state"><StateMessage tone="conflict" title={state === "stale" ? "Mutfak verisi güncel değil" : "Mutfak çakışması"}><p>Operasyon komutu göndermeden önce sunucunun son durumunu alın.</p><Button data-telemetry-id="b.kitchen-operations.kitchenoperationsworkspace.3" onClick={onRefresh}>Güncel veriyi al</Button></StateMessage></div>;
  }

  return <section className={`kitchen-workspace ${isDense ? "is-dense" : ""}`} aria-label="Mutfak ve operasyon yönetimi">
    <header className="kitchen-workspace__header">
      <div><span className="kitchen-workspace__kicker">EXPO / MUTFAK</span><h2>Mutfak ekranı</h2><p>İstasyon kodu: {stationId}{lastUpdated ? ` · Son güncelleme ${formatClockTime(lastUpdated)}` : ""}</p></div>
      <div className="kitchen-workspace__header-actions">
        <span className="kitchen-live-dot" aria-hidden="true" /><span className="kitchen-workspace__source">Canlı</span>
        {!data.liveSyncEnabled && <span className="kitchen-live-sync-badge" title="Kalem hazır olduğunda garsona bildirim gitmiyor">Garson bildirimi kapalı</span>}
        {!canOperate && canAdvance && <span className="kitchen-role-badge" title="Yalnız ilerletme yapabilirsiniz">Mutfak Personeli</span>}
        <span className={`kitchen-health-dot kitchen-health-dot--${(overallHealth ?? "unknown").toLowerCase()}`} role="img" aria-label={`Sistem durumu: ${healthStatusLabel(overallHealth)}`} />
        {onSuspendProductAvailability && <Button data-telemetry-id="b.kitchen-operations.kitchenoperationsworkspace.4"
          variant="secondary"
          disabled={!canSuspendAvailability}
          title={canSuspendAvailability ? undefined : "Bu işlem için Mutfak Şefi yetkisi gerekli"}
          onClick={openSuspendPrompt}
        >Ürün Tükendi Bildir</Button>}
        <Button data-telemetry-id="b.kitchen-operations.kitchenoperationsworkspace.5" variant="secondary" onClick={() => void onRefresh()}>{commonActions.refresh}</Button>
      </div>
    </header>

    {feedback && <div className={`kitchen-workspace__feedback kitchen-workspace__feedback--${feedback.tone}`} role={feedback.tone === "success" ? "status" : "alert"} aria-live="polite"><span>{feedback.message}</span><button data-telemetry-id="b.kitchen-operations.kitchenoperationsworkspace.6" type="button" aria-label={stateText.dismissMessage} onClick={() => setFeedback(null)}>×</button></div>}

    <div className="kitchen-workspace__toolbar">
      <div className="kitchen-workspace__stats" aria-label="Mutfak özeti">
        {/* V1-KDS-007: a card can now hold more than one order (merged by
            table), so this counts cards, not orders — labeled accordingly. */}
        <Stat label="Açık masa/sipariş" value={orderGroups.length} />
        <Stat label="Açık kalem" value={openItemCount} tone={autoDense ? "warning" : "neutral"} />
        <Stat label="Doğrulanamayan baskı" value={data.unknownDeliveries.length} tone={data.unknownDeliveries.length ? "danger" : "success"} />
        <Stat label="Yazdırma sorunu" value={(data.printJobFailures ?? []).length} tone={(data.printJobFailures ?? []).length ? "danger" : "success"} />
      </div>
      {/* V1-KDS-008: Expo (per-table) vs Tüm Gün (per-product totals) —
          same board data, two ways to look at it. */}
      {/* V1-RMD-369 (module-by-module UI audit): these two groups carried
          only a visual .is-active class, no ARIA state at all - the same
          gap V1-RMD-360 closed in Cashier's category tabs. aria-pressed
          matches TableWorkspace.tsx's own established convention for this
          exact shape (a role="group" of mutually exclusive toggle buttons),
          not role="tab"/radio, to stay consistent with that precedent. */}
      <div className="kitchen-view-mode" role="group" aria-label="Görünüm modu">
        <button data-telemetry-id="b.kitchen-operations.kitchenoperationsworkspace.7" type="button" className={viewMode === "expo" ? "is-active" : ""} aria-pressed={viewMode === "expo"} onClick={() => setViewMode("expo")}>Expo</button>
        <button data-telemetry-id="b.kitchen-operations.kitchenoperationsworkspace.8" type="button" className={viewMode === "allday" ? "is-active" : ""} aria-pressed={viewMode === "allday"} onClick={() => setViewMode("allday")}>Tüm Gün</button>
        {/* V1-KIT-014/V1-KDS-009: hidden entirely without reports.view —
            an operational report, not a locked-but-visible action like the
            86 button (V1-KDS-002's own pattern doesn't apply here). */}
        {canViewReports && onLoadPerformanceReport && <button data-telemetry-id="b.kitchen-operations.kitchenoperationsworkspace.9" type="button" className={viewMode === "report" ? "is-active" : ""} aria-pressed={viewMode === "report"} onClick={() => setViewMode("report")}>Rapor</button>}
      </div>
      <div className="kitchen-density" role="group" aria-label="Ekran yoğunluğu">
        <button data-telemetry-id="b.kitchen-operations.kitchenoperationsworkspace.10" type="button" className={densityOverride === "auto" ? "is-active" : ""} aria-pressed={densityOverride === "auto"} onClick={() => setDensityOverride("auto")}>Otomatik{autoDense && densityOverride === "auto" ? " (yoğun)" : ""}</button>
        <button data-telemetry-id="b.kitchen-operations.kitchenoperationsworkspace.11" type="button" className={densityOverride === "sparse" ? "is-active" : ""} aria-pressed={densityOverride === "sparse"} onClick={() => setDensityOverride("sparse")}>Sakin mod</button>
        <button data-telemetry-id="b.kitchen-operations.kitchenoperationsworkspace.12" type="button" className={densityOverride === "dense" ? "is-active" : ""} aria-pressed={densityOverride === "dense"} onClick={() => setDensityOverride("dense")}>Yoğun mod</button>
      </div>
    </div>

    <div className="kitchen-workspace__layout">
      <div className="kitchen-workspace__board">
        {viewMode === "report" ? (
          <PerformanceReportPanel report={report} state={reportState} />
        ) : viewMode === "allday" ? (
          allDayGroups.length === 0 ? <div className="kitchen-workspace__empty"><StateMessage tone="info" title="Aktif kalem yok"><p>Bu istasyona henüz aktif kalem gelmedi.</p></StateMessage></div> : <ul className="kitchen-allday-list" aria-label="Tüm gün toplamı">
            {allDayGroups.map((group) => group.combos.length === 1
              ? <li key={group.productId} className="kitchen-allday-row"><span className="kitchen-allday-row__qty">{group.quantity}×</span><span className="kitchen-allday-row__body"><span className="kitchen-allday-row__name">{group.productName}</span>{group.combos[0].options && <span className="kitchen-allday-row__detail">{group.combos[0].options}</span>}{group.combos[0].note && <span className="kitchen-allday-row__detail kitchen-allday-row__detail--note">Not: {group.combos[0].note}</span>}</span></li>
              : <li key={group.productId} className="kitchen-allday-row kitchen-allday-row--group"><div className="kitchen-allday-row__head"><span className="kitchen-allday-row__qty">{group.quantity}×</span><span className="kitchen-allday-row__name">{group.productName}</span></div><ul className="kitchen-allday-combos" aria-label={`${group.productName} seçenekleri`}>{group.combos.map((combo) => <li key={JSON.stringify([combo.options, combo.note])} className="kitchen-allday-combo"><span className="kitchen-allday-combo__qty">{combo.quantity}×</span><span className="kitchen-allday-row__body">{combo.options && <span>{combo.options}</span>}{combo.note && <span className="kitchen-allday-row__detail--note">Not: {combo.note}</span>}{!combo.options && !combo.note && <span className="kitchen-allday-row__detail">Sade</span>}</span></li>)}</ul></li>)}
          </ul>
        ) : state === "empty" || (orderGroups.length === 0 && readyGroups.length === 0) ? <div className="kitchen-workspace__empty"><StateMessage tone="info" title="Aktif ticket yok"><p>Bu istasyona henüz aktif ticket gelmedi.</p></StateMessage></div> : <>
          {orderGroups.map(renderGroup)}
          {readyGroups.length > 0 && <h3 id="kitchen-ready-heading">Hazır, servis bekliyor</h3>}
          {readyGroups.map(renderGroup)}
        </>}
      </div>
      <aside className="kitchen-workspace__rail" aria-label="Mutfak operasyon uyarıları">
        <HealthPanel health={data.health} backups={data.backups} />
        <UnknownPanel deliveries={data.unknownDeliveries} canManage={canManageReprints} busyKey={busyKey} onDecision={openDecision} />
        <PrintFailurePanel jobs={data.printJobFailures ?? []} tickets={data.tickets} printers={data.printers} />
        <PrinterPanel
          printers={data.printers}
          routes={data.routes}
          categories={data.categories}
          canManageRouting={canManageRouting}
          onCreateCategoryRoute={onCreateCategoryRoute}
          onSavePrinter={onSavePrinter}
        />
      </aside>
    </div>

    <ModalDialog open={cancelTarget !== null} title="Sorun bildir / iptal et" onClose={() => { if (!busyKey) setCancelTarget(null); }}>
      <form className="kitchen-decision-form" onSubmit={(event) => void submitCancel(event)}>
        <ValidationSummary title="Gerekçeyi kontrol edin" errors={formErrors} />
        {cancelTarget && <p className="kitchen-decision-form__context"><strong>{cancelTarget.map((ticket) => ticket.ticketNumber).join(", ")}</strong> iptal edilecek.</p>}
        <TextField label="Gerekçe" hint="Bu bilgi denetim kaydına geçer." value={cancelReason} onChange={(event) => setCancelReason(event.target.value)} placeholder="Örn. Malzeme bitti" autoComplete="off" />
        <div className="kitchen-decision-form__actions">
          <Button data-telemetry-id="b.kitchen-operations.kitchenoperationsworkspace.13" variant="secondary" disabled={Boolean(busyKey)} onClick={() => setCancelTarget(null)}>Vazgeç</Button>
          <Button data-telemetry-id="b.kitchen-operations.kitchenoperationsworkspace.14" type="submit" disabled={Boolean(busyKey)}>{busyKey ? "Kaydediliyor…" : "İptal et"}</Button>
        </div>
      </form>
    </ModalDialog>

    <ModalDialog open={decision !== null} title={decision === "approve" ? "Reprint onayı" : "Reprint reddi"} onClose={() => { if (!busyKey) { setDecision(null); setSelectedDelivery(null); } }}>
      <form className="kitchen-decision-form" onSubmit={(event) => void submitDecision(event)}><ValidationSummary title="Gerekçeyi kontrol edin" errors={formErrors} />{selectedDelivery && <p className="kitchen-decision-form__context"><strong>Doğrulanamayan teslimat</strong> · {compactId(selectedDelivery.id)} · deneme {selectedDelivery.attemptNumber}</p>}<TextField label={kitchenReprintText.reasonLabel} hint="İstasyonda fiziksel kontrol yapıldı mı?" value={reason} onChange={(event) => setReason(event.target.value)} placeholder="Örn. Ticket yazıcıdan çıkmadı" autoComplete="off" /><div className="kitchen-decision-form__actions"><Button data-telemetry-id="b.kitchen-operations.kitchenoperationsworkspace.15" variant="secondary" disabled={Boolean(busyKey)} onClick={() => { setDecision(null); setSelectedDelivery(null); }}>Vazgeç</Button><Button data-telemetry-id="b.kitchen-operations.kitchenoperationsworkspace.16" type="submit" disabled={Boolean(busyKey)}>{busyKey ? "Kaydediliyor…" : decision === "approve" ? "Reprint'i onayla" : "Reprint'i reddet"}</Button></div></form>
    </ModalDialog>

    <ModalDialog open={suspendPromptOpen} title="Ürün Tükendi Bildir" onClose={() => { if (!busyKey) setSuspendPromptOpen(false); }}>
      <form className="kitchen-decision-form" onSubmit={(event) => void submitSuspend(event)}>
        <ValidationSummary title="Seçimi kontrol edin" errors={formErrors} />
        {openProducts.length === 0 ? <p className="kitchen-panel__muted">Açık biletlerde ürün yok.</p> : <label>Ürün
          <select value={suspendProductId} onChange={(event) => setSuspendProductId(event.target.value)} aria-label="Tükenen ürün" disabled={Boolean(busyKey)}>
            <option value="">Seçin…</option>
            {openProducts.map((product) => <option key={product.productId} value={product.productId}>{product.productName}</option>)}
          </select>
        </label>}
        <p className="kitchen-decision-form__context">Ürün pasife alınır; Catalog Management'ta da pasif görünecektir. Ürün hâlâ satışta iken 86'lanıyorsa, yöneticiye denetlenebilir bir bildirim kaydı düşülür.</p>
        <div className="kitchen-decision-form__actions">
          <Button data-telemetry-id="b.kitchen-operations.kitchenoperationsworkspace.17" variant="secondary" disabled={Boolean(busyKey)} onClick={() => setSuspendPromptOpen(false)}>Vazgeç</Button>
          <Button data-telemetry-id="b.kitchen-operations.kitchenoperationsworkspace.18" type="submit" disabled={Boolean(busyKey) || openProducts.length === 0}>{busyKey ? "Kaydediliyor…" : "Tükendi olarak işaretle"}</Button>
        </div>
      </form>
    </ModalDialog>
  </section>;
}

function Stat({ label, value, tone = "neutral" }: { label: string; value: number; tone?: string }) {
  return <div className={`kitchen-stat kitchen-stat--${tone}`}><span>{label}</span><strong>{value}</strong></div>;
}

function formatMinutes(value: number): string {
  return `${formatDecimal(value)} dk`;
}

function formatHour(iso: string): string {
  const parsed = new Date(iso);
  return Number.isNaN(parsed.getTime()) ? iso : formatClockMinutes(parsed);
}

// V1-KIT-014/V1-KDS-009: mean AND median shown side by side on purpose —
// the research this is grounded in found a real vendor's own docs (Fresh
// KDS) warning that an average alone can hide extreme values.
function PerformanceReportPanel({ report, state }: { report: KitchenPerformanceReport | null; state: "idle" | "loading" | "error" }) {
  if (state === "loading") {
    return <div className="kitchen-workspace__empty"><StateMessage tone="info" title="Rapor yükleniyor"><p>Bugünün performans verisi alınıyor…</p></StateMessage></div>;
  }
  if (state === "error" || !report) {
    return <div className="kitchen-workspace__empty"><StateMessage tone="error" title="Rapor alınamadı"><p>Performans raporu yüklenemedi.</p></StateMessage></div>;
  }
  const maxHourlyCount = Math.max(1, ...report.hourlyVolume.map((hour) => hour.completedTicketCount));
  return <div className="kitchen-report">
    <section className="kitchen-report__stations" aria-label="İstasyon bazlı performans">
      {report.stations.length === 0 ? <p className="kitchen-panel__muted">Bu aralıkta tamamlanmış bilet yok.</p> : <table className="kitchen-report__table">
        <thead><tr><th>İstasyon</th><th>Bilet</th><th>Ortalama</th><th>Medyan</th><th>Hedef aşımı</th></tr></thead>
        <tbody>
          {report.stations.map((station) => <tr key={station.stationId}>
            <td>{station.stationId}</td>
            <td>{station.completedTicketCount}</td>
            <td>{formatMinutes(station.averageMinutes)}</td>
            <td>{formatMinutes(station.medianMinutes)}</td>
            <td className={station.targetOverrunPercentage > 0 ? "kitchen-report__overrun" : undefined}>%{formatDecimal(station.targetOverrunPercentage)}</td>
          </tr>)}
        </tbody>
      </table>}
    </section>
    <section className="kitchen-report__hourly" aria-label="Saatlik bilet hacmi">
      {report.hourlyVolume.length === 0 ? <p className="kitchen-panel__muted">Bu aralıkta veri yok.</p> : <ul className="kitchen-report__bars">
        {report.hourlyVolume.map((hour) => <li key={hour.hourStart} className="kitchen-report__bar-row">
          <span className="kitchen-report__bar-label">{formatHour(hour.hourStart)}</span>
          <span className="kitchen-report__bar-track"><span className="kitchen-report__bar-fill" style={{ width: `${(hour.completedTicketCount / maxHourlyCount) * 100}%` }} /></span>
          <span className="kitchen-report__bar-value">{hour.completedTicketCount}</span>
        </li>)}
      </ul>}
    </section>
  </div>;
}

// Expo view: one table's whole round can spread across several orders and
// stations (tickets) — V1-KDS-007 groups by table (groupByTable) so all of
// them render side by side/stacked here as one card, tracked from one place.
function OrderGroupCard({
  groupKey,
  tickets,
  now,
  canAdvance,
  canOperate,
  busyKey,
  onItemTransition,
  onUndoItem,
  onCancel,
}: {
  groupKey: string;
  tickets: readonly KitchenTicket[];
  now: number;
  canAdvance: boolean;
  canOperate: boolean;
  busyKey: string | null;
  onItemTransition: (ticket: KitchenTicket, item: KitchenTicketItem, target: KitchenTicketItem["status"]) => void;
  onUndoItem?: (ticket: KitchenTicket, item: KitchenTicketItem) => void;
  onCancel: (tickets: readonly KitchenTicket[]) => void;
}) {
  const oldestCreatedAt = tickets.reduce((oldest, t) => (Date.parse(t.createdAt) < Date.parse(oldest) ? t.createdAt : oldest), tickets[0].createdAt);
  const targetPrepMinutes = Math.max(...tickets.map((t) => t.targetPrepMinutes));
  const minutes = elapsedMinutesSince(oldestCreatedAt, now);
  const tone = ageTone(minutes, targetPrepMinutes);
  const allDone = tickets.every((t) => t.items.every((i) => i.status === "Ready" || i.status === "Served" || i.status === "Cancelled"));
  const anyCancellable = tickets.some((t) => t.status !== "Cancelled");
  // V1-KIT-012/V1-KDS-005/V1-KDS-007: every ticket in this group shares the
  // same tableId (that is what groupByTable grouped on), so the same table
  // label too - the first one is authoritative. Falls back to the
  // truncated groupKey for a table-less group, which groupByTable always
  // keys by a single orderId (never fabricates a table number).
  const tableNumber = tickets[0].tableNumber;

  return <article className={`kitchen-order kitchen-order--${tone}`}>
    <header className="kitchen-order__head">
      <div>{tableNumber
        ? <><span className="kitchen-order__label">Masa</span><span className="kitchen-order__id">{tableNumber}</span></>
        : <><span className="kitchen-order__label">Sipariş</span><span className="kitchen-order__id">{compactId(groupKey)}</span></>}</div>
      <div className={`kitchen-order__timer kitchen-order__timer--${tone}`}>{ageLabel(minutes)}<small>hedef {targetPrepMinutes} dk</small></div>
      {allDone && <span className="kitchen-order__done">✓ Tüm kalemler hazır</span>}
      {canOperate && anyCancellable && <button data-telemetry-id="b.kitchen-operations.kitchenoperationsworkspace.19" type="button" className="kitchen-flag-btn" title="Sorun bildir / iptal et" onClick={() => onCancel(tickets)}>⚠</button>}
    </header>
    <div className="kitchen-order__stations">
      {tickets.map((ticket) => <StationColumn
        key={ticket.id}
        ticket={ticket}
        now={now}
        canAdvance={canAdvance}
        busyKey={busyKey}
        onItemTransition={onItemTransition}
        onUndoItem={onUndoItem}
      />)}
    </div>
  </article>;
}

function StationColumn({
  ticket,
  now,
  canAdvance,
  busyKey,
  onItemTransition,
  onUndoItem,
}: {
  ticket: KitchenTicket;
  now: number;
  canAdvance: boolean;
  busyKey: string | null;
  onItemTransition: (ticket: KitchenTicket, item: KitchenTicketItem, target: KitchenTicketItem["status"]) => void;
  onUndoItem?: (ticket: KitchenTicket, item: KitchenTicketItem) => void;
}) {
  const done = ticket.items.every((i) => i.status === "Ready" || i.status === "Served" || i.status === "Cancelled");
  const doing = ticket.items.some((i) => i.status === "Preparing");
  return <div className="kitchen-station">
    <div className={`kitchen-station__label ${done ? "is-done" : doing ? "is-doing" : ""}`}><span className="kitchen-station__pip" />{ticket.stationId} <span className="kitchen-station__number">· {ticket.ticketNumber}</span></div>
    {ticket.items.filter((item) => item.status !== "Cancelled").map((item) => <ItemRow
      key={item.id}
      item={item}
      now={now}
      busy={busyKey === `item:${item.id}` || busyKey === `undo:${item.id}`}
      canAdvance={canAdvance}
      onAdvance={(target) => onItemTransition(ticket, item, target)}
      onUndo={onUndoItem ? () => onUndoItem(ticket, item) : undefined}
    />)}
  </div>;
}

function ItemRow({
  item,
  now,
  busy,
  canAdvance,
  onAdvance,
  onUndo,
}: {
  item: KitchenTicketItem;
  now: number;
  busy: boolean;
  canAdvance: boolean;
  onAdvance: (target: KitchenTicketItem["status"]) => void;
  onUndo?: () => void;
}) {
  const currentIndex = STAGES.indexOf(item.status as typeof STAGES[number]);
  // V1-KIT-009/V1-KDS-003: a fresh transition (Preparing/Ready/Served, never
  // Queued — nothing to undo from there) leaves a short window to undo it.
  const updatedAtMs = item.updatedAt ? Date.parse(item.updatedAt) : NaN;
  const remainingMs = Number.isFinite(updatedAtMs) ? UNDO_WINDOW_MS - (now - updatedAtMs) : 0;
  const canShowUndo = canAdvance && Boolean(onUndo) && currentIndex > 0 && remainingMs > 0;
  return <div className="kitchen-item-row">
    <div className="kitchen-item-row__main">
      <span className="kitchen-item-row__qty">{item.quantity}×</span>
      <div className="kitchen-item-row__body">
        <span className="kitchen-item-row__name">{item.productName}{item.isAgeRestricted && <span className="kitchen-age-badge" title="Servis öncesi kimlik kontrolü gerekli">🔞</span>}{item.isHeld && <span className="kitchen-held-badge" title="Bu kalem bir sonraki kurs için bekletiliyor; garson ateşlemeden hazırlamayın">⏸ Kurs bekliyor</span>}</span>
        {item.modifiers && <span className="kitchen-item-row__detail">{item.modifiers}</span>}
        {item.notes && <span className="kitchen-item-row__detail kitchen-item-row__detail--note">Not: {item.notes}</span>}
      </div>
      {canShowUndo && <button data-telemetry-id="b.kitchen-operations.kitchenoperationsworkspace.20" type="button" className="kitchen-undo-btn" disabled={busy} onClick={onUndo}>{busy ? "…" : `Geri Al · ${Math.ceil(remainingMs / 1000)}sn`}</button>}
    </div>
    {currentIndex < 0 ? null : <div className="kitchen-stepper" role="group" aria-label={`${item.productName} durumu`}>
      {STAGES.map((stage, index) => {
        const isPast = index < currentIndex;
        const isCurrent = index === currentIndex;
        const isNext = index === currentIndex + 1;
        const clickable = canAdvance && isNext && !busy;
        return <button data-telemetry-id="b.kitchen-operations.kitchenoperationsworkspace.21"
          key={stage}
          type="button"
          className={`kitchen-step ${isPast ? "is-done" : ""} ${isCurrent ? `is-current is-current--${stage.toLowerCase()}` : ""} ${isNext ? "is-next" : ""}`}
          disabled={!clickable}
          // V1-RMD-369: a stage stepper, not a toggle group - this row's
          // ONE current stage is marked the ARIA way ("step" of a process),
          // the same distinction the split-payment radiogroup (Module 3)
          // and this file's own view/density groups (aria-pressed, above)
          // draw for their different shapes.
          aria-current={isCurrent ? "step" : undefined}
          onClick={clickable ? () => onAdvance(stage) : undefined}
        >{isPast ? "✓ " : ""}{busy && isNext ? "…" : itemStatusLabels[stage]}</button>;
      })}
    </div>}
  </div>;
}

function formatBackupDate(iso: string): string {
  return formatShortDateTime(iso);
}

// V1-RMD-225: found by an independent audit (2026-09-16) - GetRecentBackupsAsync
// was fetched into KitchenData.backups on every load() but never rendered
// anywhere on this screen; a failed backup (BackupV1.ErrorMessage set) was
// visible only as a single generic health-dot color, with no way to see
// which backup failed or why. The CSS for this panel (.kitchen-backup,
// .kitchen-backup--failed) already existed, unused, since before this task.
function HealthPanel({ health, backups }: { health: KitchenHealthSnapshot | null; backups: readonly KitchenBackup[] }) {
  const lastBackup = backups[0] ?? null;
  const hasFailedBackup = backups.some((backup) => backup.status === "Failed");
  return <section className={`kitchen-panel ${hasFailedBackup ? "has-alert" : ""}`} aria-labelledby="health-heading">
    <header><div><span className="kitchen-panel__eyebrow">SİSTEM SAĞLIĞI</span><h3 id="health-heading">Veritabanı ve yedekleme</h3></div></header>
    {health && isHealthSnapshotStale(health.capturedAt) && <StateMessage tone="stale" title={healthSnapshotStaleText.title}><p>{healthSnapshotStaleMessage(health.capturedAt)}</p></StateMessage>}
    {health ? <dl className="kitchen-health">
      <div><dt>Veritabanı</dt><dd>{healthStatusLabel(health.databaseStatus)}</dd></div>
      <div><dt>Disk</dt><dd>{healthStatusLabel(health.diskStatus)} · {formatGigabytes(health.freeDiskBytes)} boş</dd></div>
      <div><dt>Son yedekleme</dt><dd>{healthStatusLabel(health.lastBackupStatus)}</dd></div>
    </dl> : <p className="kitchen-panel__muted">Sağlık verisi henüz alınamadı.</p>}
    {lastBackup && <div className={`kitchen-backup ${lastBackup.status === "Failed" ? "kitchen-backup--failed" : ""}`}>
      <span>{lastBackup.backupType} yedekleme · {formatBackupDate(lastBackup.startedAt)}</span>
      <strong>{lastBackup.status === "Completed" ? "Tamamlandı" : lastBackup.status === "Failed" ? "Başarısız" : "Devam ediyor"}</strong>
      {lastBackup.status === "Failed" && <p>Yedekleme başarısız oldu; ayrıntı sunucu günlüğündedir.</p>}
    </div>}
  </section>;
}

function UnknownPanel({ deliveries, canManage, busyKey, onDecision }: { deliveries: readonly KitchenUnknownDelivery[]; canManage: boolean; busyKey: string | null; onDecision: (delivery: KitchenUnknownDelivery, decision: "approve" | "reject") => void }) {
  return <section className={`kitchen-panel kitchen-panel--unknown ${deliveries.length ? "has-alert" : ""}`} aria-labelledby="unknown-heading"><header><div><span className="kitchen-panel__eyebrow">YAZICI KURTARMA</span><h3 id="unknown-heading">Doğrulanamayan teslimatlar</h3></div><strong>{deliveries.length}</strong></header>{deliveries.length === 0 ? <p className="kitchen-panel__muted">Bekleyen belirsiz teslimat yok.</p> : <div className="kitchen-unknown-list">{deliveries.map((delivery) => <div className="kitchen-unknown" key={delivery.id}><div><strong>{compactId(delivery.ticketId)}</strong><span>{unconfirmedDeliveryText}</span></div>{canManage ? <div className="kitchen-unknown__actions"><Button data-telemetry-id="b.kitchen-operations.kitchenoperationsworkspace.22" variant="secondary" disabled={busyKey === `delivery:${delivery.id}`} onClick={() => onDecision(delivery, "reject")}>Reddet</Button><Button data-telemetry-id="b.kitchen-operations.kitchenoperationsworkspace.23" disabled={busyKey === `delivery:${delivery.id}`} onClick={() => onDecision(delivery, "approve")}>Gerekçeli onay</Button></div> : <span className="kitchen-panel__muted">Süpervizör gerekli</span>}</div>)}</div>}</section>;
}

function PrintFailurePanel({ jobs, tickets, printers }: { jobs: readonly KitchenPrintJob[]; tickets: readonly KitchenTicket[]; printers: readonly KitchenWorkspaceProps["data"]["printers"][number][] }) {
  // V1-RMD-293: read-only visibility - there is no server action to requeue a DeadLetter job or force a
  // retry (see this task's own scope note in models.ts), so unlike UnknownPanel this has no decision buttons.
  return <section className={`kitchen-panel ${jobs.length ? "has-alert" : ""}`} aria-labelledby="print-failure-heading">
    <header><div><span className="kitchen-panel__eyebrow">YAZICI</span><h3 id="print-failure-heading">Yazdırma sorunları</h3></div><strong>{jobs.length}</strong></header>
    {jobs.length === 0 ? <p className="kitchen-panel__muted">Bekleyen yazdırma sorunu yok.</p> : <ul className="kitchen-printer-list" aria-label="Yazdırma sorunları">
      {jobs.map((job) => {
        const ticket = tickets.find((candidate) => candidate.id === job.ticketId);
        const printer = printers.find((candidate) => candidate.id === job.printerId);
        return <li key={job.id}>
          <span className={`kitchen-printer-dot ${job.status === "DeadLetter" ? "" : "is-active"}`} />
          <div>
            <strong>{ticket?.ticketNumber ?? compactId(job.ticketId)}</strong>
            <span>{printer?.name ?? compactId(job.printerId)} · {printJobStatusLabels[job.status] ?? job.status} · {job.attemptCount}/{job.maxAttempts} deneme</span>
          </div>
        </li>;
      })}
    </ul>}
  </section>;
}

function PrinterPanel({
  printers,
  routes,
  categories,
  canManageRouting,
  onCreateCategoryRoute,
  onSavePrinter,
}: {
  printers: readonly KitchenWorkspaceProps["data"]["printers"][number][];
  routes: readonly KitchenWorkspaceProps["data"]["routes"][number][];
  categories: readonly KitchenWorkspaceProps["data"]["categories"][number][];
  canManageRouting: boolean;
  onCreateCategoryRoute?: KitchenWorkspaceProps["onCreateCategoryRoute"];
  onSavePrinter?: KitchenWorkspaceProps["onSavePrinter"];
}) {
  const categoryName = (id: string | null) => categories.find((category) => category.id === id)?.name ?? id;
  const categoryRoutes = routes.filter((route) => route.routeLevel === "Category" && route.isActive);
  // Every category already routed can't take a second active route (the
  // same category-level uniqueness kitchen.printer_routes itself enforces)
  // - offering it again would just fail server-side on submit.
  const routedCategoryIds = new Set(categoryRoutes.map((route) => route.categoryId));
  const availableCategories = categories.filter((category) => !routedCategoryIds.has(category.id));

  const [selectedCategoryId, setSelectedCategoryId] = useState("");
  const [selectedPrinterId, setSelectedPrinterId] = useState("");
  const [routeBusy, setRouteBusy] = useState(false);
  const [routeFeedback, setRouteFeedback] = useState<Feedback>(null);
  const [printerForm, setPrinterForm] = useState<{ id: string | null; input: KitchenPrinterInput } | null>(null);
  const [printerBusy, setPrinterBusy] = useState(false);
  const [printerFeedback, setPrinterFeedback] = useState<Feedback>(null);

  function openPrinterForm(printer: KitchenPrinter | null) {
    setPrinterFeedback(null);
    setPrinterForm({
      id: printer?.id ?? null,
      input: {
        name: printer?.name ?? "",
        stationId: printer?.stationId ?? "",
        ipAddress: printer?.ipAddress ?? "",
        port: printer?.port ?? 9100,
        profile: (printer?.profile as KitchenPrinterProfile | null | undefined) ?? "Default",
        isActive: printer?.isActive ?? true,
      },
    });
  }

  function changePrinterForm(change: Partial<KitchenPrinterInput>) {
    setPrinterForm((current) => current && { ...current, input: { ...current.input, ...change } });
  }

  async function submitPrinter(event: FormEvent) {
    event.preventDefault();
    if (!onSavePrinter || !printerForm) return;
    const invalid = printerInputError(printerForm.input);
    if (invalid) {
      setPrinterFeedback({ tone: "error", message: invalid });
      return;
    }
    setPrinterBusy(true);
    setPrinterFeedback(null);
    try {
      await onSavePrinter(printerForm.id, printerForm.input);
      setPrinterForm(null);
      setPrinterFeedback({ tone: "success", message: "Yazıcı kaydedildi." });
    } catch (error) {
      setPrinterFeedback({ tone: "error", message: error instanceof KitchenOperationsApiError ? printerErrorText(error) : "Yazıcı kaydedilemedi." });
    } finally {
      setPrinterBusy(false);
    }
  }

  async function submitCategoryRoute(event: FormEvent) {
    event.preventDefault();
    if (!onCreateCategoryRoute || !selectedCategoryId || !selectedPrinterId) return;
    setRouteBusy(true);
    setRouteFeedback(null);
    try {
      await onCreateCategoryRoute(selectedCategoryId, selectedPrinterId);
      setRouteFeedback({ tone: "success", message: "Kategori rotası kaydedildi." });
      setSelectedCategoryId("");
      setSelectedPrinterId("");
    } catch (error) {
      setRouteFeedback({ tone: "error", message: error instanceof KitchenOperationsApiError ? error.message : "Rota kaydedilemedi." });
    } finally {
      setRouteBusy(false);
    }
  }

  return <section className="kitchen-panel" aria-labelledby="printer-heading">
    <header><div><span className="kitchen-panel__eyebrow">DONANIM</span><h3 id="printer-heading">Yazıcı rotaları</h3></div><span>{printers.filter((printer) => printer.isActive).length}/{printers.length} aktif</span></header>
    {printers.length === 0 ? <p className="kitchen-panel__muted">Yapılandırılmış yazıcı yok.</p> : <ul className="kitchen-printer-list">{printers.map((printer) => <li key={printer.id}><span className={`kitchen-printer-dot ${printer.isActive ? "is-active" : ""}`} /><div><strong>{printer.name}</strong><span>{printer.stationId} · {routes.filter((route) => route.printerId === printer.id && route.isActive).length} aktif rota{printer.ipAddress ? ` · ${printer.ipAddress}:${printer.port ?? ""}` : " · adres girilmemiş"}{printer.profile ? ` · ${printerProfileLabels[printer.profile as KitchenPrinterProfile] ?? printer.profile}` : ""}</span></div>{canManageRouting && onSavePrinter && <Button data-telemetry-id="b.kitchen-operations.kitchenoperationsworkspace.26" type="button" variant="secondary" onClick={() => openPrinterForm(printer)}>Düzenle</Button>}</li>)}</ul>}

    {printerFeedback && !printerForm && <p className={`kitchen-route-form__feedback kitchen-route-form__feedback--${printerFeedback.tone}`}>{printerFeedback.message}</p>}
    {canManageRouting && onSavePrinter && !printerForm && <Button data-telemetry-id="b.kitchen-operations.kitchenoperationsworkspace.25" type="button" variant="secondary" onClick={() => openPrinterForm(null)}>Yazıcı ekle</Button>}
    {canManageRouting && onSavePrinter && printerForm && <form className="kitchen-route-form" onSubmit={(event) => void submitPrinter(event)} aria-label={printerForm.id ? "Yazıcıyı düzenle" : "Yazıcı ekle"}>
      <p className="kitchen-panel__muted">Yazıcının adresi işletme ağındaki bir IP (192.168.x.x, 10.x.x.x, 172.16-31.x.x) ya da ana bilgisayar adı (örn. host.docker.internal) olabilir; bu bilgisayardaki simülatör için 127.0.0.1 veya localhost girilebilir. Standart ağ yazıcılarında port 9100'dür.</p>
      {printerFeedback && <p className={`kitchen-route-form__feedback kitchen-route-form__feedback--${printerFeedback.tone}`}>{printerFeedback.message}</p>}
      <label>Yazıcı adı
        <input value={printerForm.input.name} onChange={(event) => changePrinterForm({ name: event.target.value })} maxLength={200} required disabled={printerBusy} />
      </label>
      <label>İstasyon
        <input value={printerForm.input.stationId} onChange={(event) => changePrinterForm({ stationId: event.target.value })} maxLength={100} required disabled={printerBusy} />
      </label>
      <label>Ağ adresi (IP veya ana bilgisayar adı)
        <input value={printerForm.input.ipAddress} onChange={(event) => changePrinterForm({ ipAddress: event.target.value })} inputMode="decimal" placeholder="192.168.1.50" required disabled={printerBusy} />
      </label>
      <label>Port
        <input type="number" min={1} max={65535} value={printerForm.input.port} onChange={(event) => changePrinterForm({ port: Number(event.target.value) })} required disabled={printerBusy} />
      </label>
      <label>Yazıcı markası (Türkçe karakterler için)
        <select value={printerForm.input.profile} onChange={(event) => changePrinterForm({ profile: event.target.value as KitchenPrinterProfile })} disabled={printerBusy}>
          {(Object.keys(printerProfileLabels) as KitchenPrinterProfile[]).map((profile) => <option key={profile} value={profile}>{printerProfileLabels[profile]}</option>)}
        </select>
      </label>
      {printerForm.id && <label className="kitchen-route-form__check"><input type="checkbox" checked={printerForm.input.isActive} onChange={(event) => changePrinterForm({ isActive: event.target.checked })} disabled={printerBusy} /> Yazıcı aktif</label>}
      <div className="kitchen-route-form__actions">
        <Button data-telemetry-id="b.kitchen-operations.kitchenoperationsworkspace.27" type="submit" disabled={printerBusy || !printerForm.input.name.trim() || !printerForm.input.stationId.trim() || !printerForm.input.ipAddress.trim()}>{printerBusy ? "Kaydediliyor…" : "Kaydet"}</Button>
        <Button data-telemetry-id="b.kitchen-operations.kitchenoperationsworkspace.28" type="button" variant="secondary" onClick={() => { setPrinterForm(null); setPrinterFeedback(null); }} disabled={printerBusy}>Vazgeç</Button>
      </div>
    </form>}

    {categoryRoutes.length > 0 && <ul className="kitchen-printer-list" aria-label="Kategori yönlendirmeleri">
      {categoryRoutes.map((route) => <li key={route.id}>
        <span className="kitchen-printer-dot is-active" />
        <div><strong>{categoryName(route.categoryId)}</strong><span>→ {printers.find((printer) => printer.id === route.printerId)?.name ?? route.printerId}</span></div>
      </li>)}
    </ul>}

    {canManageRouting && onCreateCategoryRoute && <form className="kitchen-route-form" onSubmit={(event) => void submitCategoryRoute(event)}>
      <p className="kitchen-panel__muted">Bir ürün grubunun tamamını tek yazıcıya yönlendir (örn. "Izgara" grubu ızgara yazıcısına).</p>
      {routeFeedback && <p className={`kitchen-route-form__feedback kitchen-route-form__feedback--${routeFeedback.tone}`}>{routeFeedback.message}</p>}
      <label>Ürün grubu
        <select value={selectedCategoryId} onChange={(event) => setSelectedCategoryId(event.target.value)} aria-label="Ürün grubu" disabled={routeBusy}>
          <option value="">Seçin…</option>
          {availableCategories.map((category) => <option key={category.id} value={category.id}>{category.name}</option>)}
        </select>
      </label>
      <label>Yazıcı
        <select value={selectedPrinterId} onChange={(event) => setSelectedPrinterId(event.target.value)} aria-label="Yazıcı" disabled={routeBusy}>
          <option value="">Seçin…</option>
          {printers.filter((printer) => printer.isActive).map((printer) => <option key={printer.id} value={printer.id}>{printer.name}</option>)}
        </select>
      </label>
      <Button data-telemetry-id="b.kitchen-operations.kitchenoperationsworkspace.24" type="submit" variant="secondary" disabled={routeBusy || !selectedCategoryId || !selectedPrinterId}>{routeBusy ? "Kaydediliyor…" : "Rota ekle"}</Button>
    </form>}
  </section>;
}
