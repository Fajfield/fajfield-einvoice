"""Logging and tracing: every operation gets a trace id, a duration and structured fields. Plug in any sink."""
import json
import secrets
import sys
import time as _time
from datetime import datetime, timezone

ORDER = {'debug': 10, 'info': 20, 'warn': 30, 'error': 40, 'silent': 99}


def console_sink(e: dict):
    """Human-readable lines: `12:01:22.351 INFO  build.done [tr_8f2a] Built INV-1 4 ms`."""
    head = f"{e['time'][11:23]} {e['level'].upper():<5} {e['event']}{' [' + e['traceId'] + ']' if e.get('traceId') else ''} {e['message']}{' ' + str(e['ms']) + ' ms' if e.get('ms') is not None else ''}"
    if e.get('data'):
        head += ' ' + json.dumps(e['data'], default=str)
    print(head, file=sys.stderr if e['level'] in ('warn', 'error') else sys.stdout)


def json_sink(write=print):
    """One JSON object per line, for log collectors."""
    return lambda e: write(json.dumps(e, default=str))


class MemorySink:
    """Keeps entries in memory: handy in tests and for attaching to a support report."""
    def __init__(self, max_entries=1000):
        self.entries, self.max = [], max_entries

    def __call__(self, e):
        self.entries.append(e)
        if len(self.entries) > self.max:
            self.entries.pop(0)

    def clear(self):
        self.entries.clear()


def memory_sink(max_entries=1000):
    return MemorySink(max_entries)


def new_trace_id():
    return 'tr_' + secrets.token_hex(4)


class Logger:
    def __init__(self, level='warn', sink=None, trace_id=None):
        self.level = level
        self.sinks = sink if isinstance(sink, list) else ([sink] if sink else [console_sink])
        self.trace_id = trace_id

    def _emit(self, level, event, message, data=None, ms=None):
        if ORDER[level] < ORDER[self.level]:
            return
        e = {'time': datetime.now(timezone.utc).isoformat(timespec='milliseconds').replace('+00:00', 'Z'), 'level': level, 'event': event, 'message': message}
        if self.trace_id: e['traceId'] = self.trace_id
        if ms is not None: e['ms'] = ms
        if data: e['data'] = data
        for s in self.sinks:
            try:
                s(e)
            except Exception:  # noqa: BLE001 - a broken sink must never break invoicing
                pass

    def debug(self, event, message, data=None): self._emit('debug', event, message, data)
    def info(self, event, message, data=None): self._emit('info', event, message, data)
    def warn(self, event, message, data=None): self._emit('warn', event, message, data)
    def error(self, event, message, data=None): self._emit('error', event, message, data)

    def child(self, trace_id):
        """A logger whose entries all carry this trace id."""
        return Logger(self.level, self.sinks, trace_id)

    def time(self, event, fn):
        """Runs fn, logging how long it took (and the error, if it raises)."""
        t0 = _time.perf_counter()
        try:
            r = fn()
            self._emit('debug', event, 'done', None, round((_time.perf_counter() - t0) * 1000, 1))
            return r
        except Exception as err:
            self._emit('error', event, str(err), None, round((_time.perf_counter() - t0) * 1000, 1))
            raise


def create_logger(level='warn', sink=None, trace_id=None):
    return Logger(level, sink, trace_id)


silent_logger = Logger('silent', [lambda e: None])
