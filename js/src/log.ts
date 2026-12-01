// Logging and tracing: every operation gets a trace id, a duration and structured fields, so a problem in
// production can be followed end to end. Plug in any sink (console, file, your logger, a test buffer).
export type Level = 'debug' | 'info' | 'warn' | 'error' | 'silent';
const ORDER: Record<Level, number> = { debug: 10, info: 20, warn: 30, error: 40, silent: 99 };

export type LogEntry = { time: string; level: Exclude<Level, 'silent'>; event: string; message: string; traceId?: string; ms?: number; data?: Record<string, unknown> };
export type Sink = (e: LogEntry) => void;

export type Logger = {
  level: Level;
  debug(event: string, message: string, data?: Record<string, unknown>): void;
  info(event: string, message: string, data?: Record<string, unknown>): void;
  warn(event: string, message: string, data?: Record<string, unknown>): void;
  error(event: string, message: string, data?: Record<string, unknown>): void;
  /** A logger whose entries all carry this trace id. */
  child(traceId: string): Logger;
  /** Runs fn, logging how long it took (and the error, if it throws). */
  time<T>(event: string, fn: () => T): T;
};

/** Human-readable lines: `12:01:22.351 INFO  build.done [tr_8f2a] Built INV-1 (3 lines) 4 ms`. */
export const consoleSink: Sink = (e) => {
  const head = `${e.time.slice(11, 23)} ${e.level.toUpperCase().padEnd(5)} ${e.event}${e.traceId ? ` [${e.traceId}]` : ''} ${e.message}${e.ms != null ? ` ${e.ms} ms` : ''}`;
  const fn = e.level === 'error' ? console.error : e.level === 'warn' ? console.warn : console.log;
  e.data && Object.keys(e.data).length ? fn(head, e.data) : fn(head);
};

/** One JSON object per line, for log collectors. */
export const jsonSink = (write: (line: string) => void = (l) => console.log(l)): Sink => (e) => write(JSON.stringify(e));

/** Keeps entries in memory: handy in tests and for attaching to a support report. */
export function memorySink(max = 1000): Sink & { entries: LogEntry[]; clear(): void } {
  const entries: LogEntry[] = [];
  const s = ((e: LogEntry) => { entries.push(e); if (entries.length > max) entries.shift(); }) as Sink & { entries: LogEntry[]; clear(): void };
  s.entries = entries; s.clear = () => { entries.length = 0; };
  return s;
}

export function createLogger(opts: { level?: Level; sink?: Sink | Sink[]; traceId?: string } = {}): Logger {
  const sinks = opts.sink ? (Array.isArray(opts.sink) ? opts.sink : [opts.sink]) : [consoleSink];
  const make = (traceId?: string): Logger => {
    const lg: Logger = {
      level: opts.level ?? 'warn',
      debug: (ev, m, d) => emit('debug', ev, m, d),
      info: (ev, m, d) => emit('info', ev, m, d),
      warn: (ev, m, d) => emit('warn', ev, m, d),
      error: (ev, m, d) => emit('error', ev, m, d),
      child: (id) => make(id),
      time: (ev, fn) => {
        const t0 = now();
        try { const r = fn(); emit('debug', ev, 'done', undefined, round(now() - t0)); return r; }
        catch (err) { emit('error', ev, String((err as Error)?.message ?? err), undefined, round(now() - t0)); throw err; }
      },
    };
    function emit(level: Exclude<Level, 'silent'>, event: string, message: string, data?: Record<string, unknown>, ms?: number) {
      if (ORDER[level] < ORDER[lg.level]) return;
      const e: LogEntry = { time: new Date().toISOString(), level, event, message, ...(traceId ? { traceId } : {}), ...(ms != null ? { ms } : {}), ...(data ? { data } : {}) };
      for (const s of sinks) { try { s(e); } catch { /* a broken sink must never break invoicing */ } }
    }
    return lg;
  };
  return make(opts.traceId);
}

/** A logger that discards everything (the default, so the SDK is silent unless you ask). */
export const silentLogger: Logger = createLogger({ level: 'silent', sink: () => {} });

const now = () => (typeof performance !== 'undefined' ? performance.now() : Date.now());
const round = (n: number) => Math.round(n * 10) / 10;
export const newTraceId = () => 'tr_' + Math.random().toString(36).slice(2, 10);
