/**
 * Burst load test: 37 concurrent chat requests against the orchestrator.
 * Mix: 10 routing-only, 12 ticket, 15 knowledge.
 *
 * Prerequisites:
 *   - Orchestrator API running (mock agents + real or mock router model)
 *   - Bearer token in ORCH_TOKEN (or BASE_URL defaults)
 *
 * Run:
 *   k6 run load/burst.js
 *   k6 run -e BASE_URL=http://127.0.0.1:5080 -e ORCH_TOKEN=eyJ... load/burst.js
 */

import http from 'k6/http';
import { check, sleep } from 'k6';
import { Trend } from 'k6/metrics';

const BASE_URL = __ENV.BASE_URL || 'http://127.0.0.1:5080';
const TOKEN = __ENV.ORCH_TOKEN || '';

const totalLatency = new Trend('orch_total_latency_ms', true);
const ttft = new Trend('orch_ttft_ms', true);

const ROUTING_ONLY = 10;
const TICKET = 12;
const KNOWLEDGE = 15;
const TOTAL = ROUTING_ONLY + TICKET + KNOWLEDGE; // 37

export const options = {
  scenarios: {
    burst: {
      executor: 'per-vu-iterations',
      vus: TOTAL,
      iterations: 1,
      maxDuration: '3m',
      gracefulStop: '30s',
    },
  },
  thresholds: {
    http_req_failed: ['rate<0.05'],
    orch_total_latency_ms: ['p(50)<15000', 'p(95)<45000'],
  },
};

function messageForVu(vu) {
  // VU ids are 1-based.
  if (vu <= ROUTING_ONLY) {
    return { kind: 'routing', message: 'What is the capital of France?' };
  }
  if (vu <= ROUTING_ONLY + TICKET) {
    return { kind: 'tickets', message: 'My laptop will not turn on, please open a ticket' };
  }
  return { kind: 'knowledge', message: 'What is the remote work policy?' };
}

function parseSseTimings(body, started) {
  const firstTokenIdx = body.indexOf('event: token');
  let firstTokenMs = null;
  if (firstTokenIdx >= 0) {
    // Approximate TTFT from when we finished receiving the body segment;
    // k6 gives total duration — use a proportional estimate from byte offset when possible.
    firstTokenMs = (firstTokenIdx / Math.max(body.length, 1)) * (Date.now() - started);
  }
  return { firstTokenMs, totalMs: Date.now() - started };
}

export default function () {
  if (!TOKEN) {
    throw new Error('Set ORCH_TOKEN to a valid employee JWT');
  }

  const { kind, message } = messageForVu(__VU);
  const url = `${BASE_URL}/v1/chat?stream=true`;
  const started = Date.now();

  const res = http.post(
    url,
    JSON.stringify({ message, locale: 'en' }),
    {
      headers: {
        Authorization: `Bearer ${TOKEN}`,
        'Content-Type': 'application/json',
        Accept: 'text/event-stream',
      },
      tags: { kind },
      timeout: '90s',
    }
  );

  const timings = parseSseTimings(res.body || '', started);
  totalLatency.add(res.timings.duration, { kind });
  if (timings.firstTokenMs != null) {
    ttft.add(Math.min(timings.firstTokenMs, res.timings.duration), { kind });
  } else {
    // Non-stream or no token events — treat total as TTFT upper bound for routing-only errors.
    ttft.add(res.timings.duration, { kind });
  }

  check(res, {
    'status is 200': (r) => r.status === 200,
    'has SSE body': (r) => (r.body || '').length > 0,
  });

  sleep(0.01);
}

export function handleSummary(data) {
  const pick = (metric) => {
    const m = data.metrics[metric];
    if (!m || !m.values) return null;
    return {
      p50: m.values['p(50)'],
      p95: m.values['p(95)'],
      avg: m.values.avg,
      max: m.values.max,
    };
  };

  const summary = {
    scenario: 'burst-37',
    mix: { routing_only: ROUTING_ONLY, tickets: TICKET, knowledge: KNOWLEDGE },
    orch_total_latency_ms: pick('orch_total_latency_ms'),
    orch_ttft_ms: pick('orch_ttft_ms'),
    http_req_duration: pick('http_req_duration'),
  };

  console.log(JSON.stringify(summary, null, 2));
  return {
    stdout: `\nBurst summary\n${JSON.stringify(summary, null, 2)}\n`,
  };
}
