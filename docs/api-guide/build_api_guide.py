"""Builds the bilingual (English / Arabic) Orchestrator API developer guide.

Renders HTML with the application brand and prints it to PDF via headless Chrome:

    python3 docs/api-guide/build_api_guide.py
"""

from __future__ import annotations

import html
import json
import shutil
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
OUT_DIR = Path(__file__).resolve().parent
HTML_PATH = OUT_DIR / "api-guide.html"
PDF_PATH = ROOT / "docs" / "Orchestrator-API-Guide-EN-AR.pdf"
PUBLISH_PDF = ROOT / "publish" / "iis" / "docs" / "Orchestrator-API-Guide-EN-AR.pdf"
FONTS = (ROOT / "src" / "Orchestrator.Api" / "wwwroot" / "fonts").as_uri()
CHROME = "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome"

VERSION = "1.0"
DATE_EN = "December 2026"
DATE_AR = "ديسمبر 2026"


def esc(text: str) -> str:
    return html.escape(text, quote=False)


def pretty(obj) -> str:
    return json.dumps(obj, indent=2, ensure_ascii=False)


# --------------------------------------------------------------------------------------
# Shared code samples (identical in both languages; always rendered left-to-right)
# --------------------------------------------------------------------------------------

ENV_SETUP = """export BASE_URL="https://orchestrator.your-company.com"
export API_KEY="orch_live_xxxxxxxxxxxxxxxxxxxxxxxx"
export USER_EMAIL="alice@your-company.com\""""

QUICK_ME = """curl -s "$BASE_URL/auth/me" \\
  -H "Authorization: Bearer $API_KEY" \\
  -H "X-User-Email: $USER_EMAIL\""""

QUICK_CHAT = """curl -s -X POST "$BASE_URL/v1/chat?stream=false" \\
  -H "Authorization: Bearer $API_KEY" \\
  -H "X-User-Email: $USER_EMAIL" \\
  -H "Content-Type: application/json" \\
  -d '{ "message": "What is the remote work policy?", "locale": "en" }'"""

HEADERS_SAMPLE = """Authorization: Bearer orch_live_xxxxxxxxxxxxxxxxxxxxxxxx
X-User-Email: alice@your-company.com
Content-Type: application/json"""

ME_RESPONSE = pretty({
    "employee_id": "alice@your-company.com",
    "display_name": "alice@your-company.com",
    "roles": ["employee", "assistant_admin"],
})

CHAT_REQUEST = pretty({
    "message": "What is the remote work policy?",
    "session_id": None,
    "locale": "en",
})

CHAT_RESPONSE = pretty({
    "turn_id": "6f1c2a9e-3b7d-4d0a-9a51-2f7e8c4b1d20",
    "session_id": "b2e4f0c1-8a3d-4e6f-9b12-7c5d3a1e9f08",
    "answer": "Employees may work remotely up to two days per week...",
    "outcome": "answered",
    "remaining_quota": 49,
    "sources": ["knowledge"],
    "confirmation": None,
    "hops": 1,
    "answer_source": "agent",
    "latency_ms": 1840,
    "tool_calls": [
        {"seq": 1, "agent": "knowledge", "request": "remote work policy",
         "status": "done", "latency_ms": 1210}
    ],
    "citations": [
        {"document_id": "hr-policy-2026", "file_name": "HR-Policy.pdf",
         "chunk_index": 12, "snippet": "Remote work is permitted...", "score": 0.87}
    ],
})

CHAT_CONFIRM = pretty({
    "outcome": "needs_confirmation",
    "answer": "I will open an IT ticket: 'Laptop not charging'. Confirm?",
    "confirmation": {
        "action_id": "a41d9c3e-0f5b-4b8e-8d2c-91e7f6a0b354",
        "agent": "it_support",
        "draft_summary": "Open IT ticket: Laptop not charging",
    },
})

SSE_CURL = """curl -N -X POST "$BASE_URL/v1/chat" \\
  -H "Authorization: Bearer $API_KEY" \\
  -H "X-User-Email: $USER_EMAIL" \\
  -H "Content-Type: application/json" \\
  -H "Accept: text/event-stream" \\
  -d '{ "message": "Open an IT support ticket" }'"""

SSE_STREAM = """event: status
data: {"text":"Contacting it_support...","agent":"it_support"}

event: token
data: {"text":"I will open "}

event: token
data: {"text":"an IT ticket for you."}

event: done
data: {"turn_id":"6f1c...","session_id":"b2e4...","remaining_quota":48,
       "outcome":"needs_confirmation","hops":1,"answer_source":"agent",
       "latency_ms":2310,"answer":"I will open an IT ticket for you.",
       "sources":["it_support"],"tool_calls":[...],"citations":[]}"""

SESSION_CURL = """curl -s -X DELETE "$BASE_URL/v1/session" \\
  -H "Authorization: Bearer $API_KEY" \\
  -H "X-User-Email: $USER_EMAIL\""""

QUOTA_CURL = """curl -s "$BASE_URL/v1/quota" \\
  -H "Authorization: Bearer $API_KEY" \\
  -H "X-User-Email: $USER_EMAIL\""""

QUOTA_RESPONSE = pretty({
    "limit": 50,
    "used": 1,
    "remaining": 49,
    "exempt": False,
    "resets_at_timezone": "Asia/Riyadh",
    "date": "2026-12-03",
})

FEEDBACK_REQUEST = pretty({
    "turn_id": "6f1c2a9e-3b7d-4d0a-9a51-2f7e8c4b1d20",
    "rating": 1,
    "comment": "Helpful and accurate",
    "corrected_answer": None,
    "agent_name": "knowledge",
    "answer_source": "agent",
})

FEEDBACK_RESPONSE = pretty({
    "id": "0d7f3b2a-5c1e-4a9b-8f6d-2e4c1b7a9d35",
    "turn_id": "6f1c2a9e-3b7d-4d0a-9a51-2f7e8c4b1d20",
    "rating": 1,
    "created_at": "2026-12-03T09:41:27.512+00:00",
    "agent_name": "knowledge",
    "forwarded_to_agent": False,
})

KEY_CREATE_CURL = """curl -s -X POST "$BASE_URL/admin/api-keys" \\
  -H "Authorization: Bearer $API_KEY" \\
  -H "X-User-Email: $USER_EMAIL" \\
  -H "Content-Type: application/json" \\
  -d '{ "name": "HR Portal", "roles": ["employee"] }'"""

KEY_CREATE_RESPONSE = pretty({
    "id": "3c9a7e15-2b4d-4f8a-9e61-0d5b8c2f7a49",
    "name": "HR Portal",
    "key_prefix": "orch_live_7Kq2",
    "roles": ["employee"],
    "token": "orch_live_7Kq2...(full secret, shown once)",
    "note": "Store this token now. It will not be shown again.",
    "required_headers": {
        "authorization": "Bearer <token>",
        "user_email": "X-User-Email",
    },
})

KEY_REVOKE_CURL = """curl -s -X DELETE "$BASE_URL/admin/api-keys/{id}" \\
  -H "Authorization: Bearer $API_KEY" \\
  -H "X-User-Email: $USER_EMAIL\""""

ERR_400 = pretty({"code": "invalid_request", "message": "message is required."})
ERR_429 = pretty({"code": "quota_exceeded", "message": "Daily limit reached.", "remaining_quota": 0})
ERR_EMAIL = pretty({"error": "Header X-User-Email is required for API key requests."})

JS_SAMPLE = """const res = await fetch(`${BASE_URL}/v1/chat?stream=false`, {
  method: "POST",
  headers: {
    "Authorization": `Bearer ${API_KEY}`,
    "X-User-Email": userEmail,
    "Content-Type": "application/json",
  },
  body: JSON.stringify({ message, session_id: sessionId ?? null, locale: "ar" }),
});
if (res.status === 429) { /* quota_exceeded or in_flight: back off */ }
if (!res.ok) throw new Error(`Orchestrator error ${res.status}`);
const turn = await res.json();
sessionId = turn.session_id;   // reuse to keep the conversation context"""

CSHARP_SAMPLE = """var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
http.DefaultRequestHeaders.Authorization = new("Bearer", apiKey);

using var req = new HttpRequestMessage(HttpMethod.Post, "/v1/chat?stream=false")
{
    Content = JsonContent.Create(new { message = "My leave balance?", locale = "en" })
};
req.Headers.Add("X-User-Email", userEmail);   // required on every request

var res = await http.SendAsync(req);
res.EnsureSuccessStatusCode();
var turn = await res.Content.ReadFromJsonAsync<JsonElement>();"""

# --------------------------------------------------------------------------------------
# Localized content
# --------------------------------------------------------------------------------------

EN = {
    "lang": "en", "dir": "ltr", "page": "en",
    "cover_kicker": "Developer Documentation",
    "cover_title": "Orchestrator API",
    "cover_sub": "Integration guide for third-party applications",
    "cover_meta": [("Version", VERSION), ("Published", DATE_EN), ("Audience", "Software developers & integrators")],
    "cover_lang": "English edition",
    "toc_title": "Contents",
    "toc": [
        ("1", "Introduction", "What the Orchestrator is and how it works"),
        ("2", "Getting started", "Prerequisites, API key and your first call"),
        ("3", "Authentication & identity", "Required headers, roles and requester email"),
        ("4", "Conventions", "Base URL, formats, limits and sessions"),
        ("5", "Endpoint reference", "Chat, streaming, session, quota, feedback, identity"),
        ("6", "Administration API", "Configuration, agents and API key management"),
        ("7", "Errors", "HTTP status codes, error bodies and turn outcomes"),
        ("8", "Best practices & security", "Production checklist and code samples"),
    ],
    # Section 1
    "s1": "Introduction",
    "s1_lead": ("The <b>Orchestrator</b> is THIQAH's AI gateway behind the <b>Employee Assistant</b>. "
                "It receives a natural-language request, understands the intent, and routes it to the right "
                "specialised agent &mdash; for example a policy knowledge base or the IT-support ticketing system &mdash; "
                "then returns a single, consistent answer with sources."),
    "s1_what_title": "What you can build",
    "s1_what": [
        "Embed the Employee Assistant inside portals, intranets, mobile apps or chat channels.",
        "Ask questions about company policies and procedures and receive cited answers.",
        "Trigger actions such as opening support tickets, with explicit user confirmation.",
        "Collect user feedback to continuously improve answer quality.",
        "Automate administration: agents, prompts, quotas and configuration.",
    ],
    "s1_flow_title": "How a request flows",
    "s1_flow": [
        ("Your application", "Sends the user message with an API key and the user's email."),
        ("Orchestrator", "Authenticates, applies quotas, detects intent and selects an agent."),
        ("Specialised agents", "Knowledge, IT support and other configured back-end services."),
        ("Response", "One answer with outcome, sources, citations and session context."),
    ],
    "s1_concepts_title": "Key concepts",
    "s1_concepts": [
        ("API key", "A secret token (<code>orch_live_…</code>) that identifies your integration."),
        ("Requester", "The end user on whose behalf you call, identified by the <code>X-User-Email</code> header."),
        ("Turn", "One request/response exchange, identified by <code>turn_id</code>."),
        ("Session", "A conversation thread that keeps context across turns, identified by <code>session_id</code>."),
        ("Agent", "A back-end service the Orchestrator routes to (e.g. <code>knowledge</code>, <code>it_support</code>)."),
        ("Quota", "The daily number of chat requests allowed per requester."),
    ],
    # Section 2
    "s2": "Getting started",
    "s2_prereq_title": "Prerequisites",
    "s2_prereq": [
        "The base URL of your Orchestrator deployment (provided by the platform administrator).",
        "An API key issued for your application.",
        "The email address of the end user you are calling on behalf of.",
    ],
    "s2_key_title": "Obtaining an API key",
    "s2_key_steps": [
        "An administrator signs in to the Orchestrator console.",
        "Opens the <b>API</b> tab and selects <b>Generate key</b>.",
        "Enters an integration name (e.g. <i>HR Portal</i>) and the roles to grant.",
        "Copies the token immediately &mdash; it is displayed only once.",
    ],
    "s2_key_note": ("Treat the API key like a password. Store it in a secrets vault or server-side configuration "
                    "&mdash; never in browser code, mobile binaries or source control."),
    "s2_quick_title": "Your first call in three steps",
    "s2_step1": "Set your environment variables",
    "s2_step2": "Verify your credentials",
    "s2_step2_note": "A successful response returns the identity that the Orchestrator will use for this user:",
    "s2_step3": "Send your first chat message",
    # Section 3
    "s3": "Authentication & identity",
    "s3_lead": ("Every request must carry two headers. The API key authenticates <i>your application</i>; "
                "the email header identifies <i>the end user</i>. Requests missing either header are rejected."),
    "s3_headers_cols": ["Header", "Required", "Description"],
    "s3_headers": [
        ("Authorization", "Yes", "<code>Bearer &lt;api_key&gt;</code> &mdash; the integration key, prefix <code>orch_live_</code>."),
        ("X-User-Email", "Yes", "Email of the end user. Becomes the requester identity."),
        ("Content-Type", "For bodies", "<code>application/json</code> on POST and PUT requests."),
        ("Accept", "Optional", "<code>text/event-stream</code> when consuming the streaming chat."),
    ],
    "s3_identity_title": "How the requester email is used",
    "s3_identity": [
        "It becomes the <code>employee_id</code> for the request.",
        "Sessions, daily quotas and feedback ownership are tracked per email.",
        "Administrative changes are audited against this email.",
        "Always send the real email of the signed-in user &mdash; do not share one email for all users.",
    ],
    "s3_roles_title": "Roles",
    "s3_roles_cols": ["Role", "Grants access to"],
    "s3_roles": [
        ("employee", "Chat, streaming chat, session reset, quota, feedback and <code>/auth/me</code>. Always included."),
        ("assistant_admin", "Everything above plus all <code>/admin/*</code> endpoints, including API key management."),
    ],
    "s3_roles_note": ("Keys created without an explicit role list receive both roles. "
                      "For end-user integrations, request a key with the <code>employee</code> role only."),
    # Section 4
    "s4": "Conventions",
    "s4_cols": ["Topic", "Convention"],
    "s4_rows": [
        ("Base URL", "Provided per environment, e.g. <code>https://orchestrator.your-company.com</code>. Use HTTPS in production."),
        ("Format", "JSON request and response bodies, UTF-8 encoded. Field names use <code>snake_case</code>."),
        ("Identifiers", "<code>turn_id</code>, <code>session_id</code> and key ids are UUIDs."),
        ("Timestamps", "ISO&nbsp;8601 with UTC offset, e.g. <code>2026-12-03T09:41:27+00:00</code>."),
        ("Message size", "A chat message may contain up to 2,000 characters."),
        ("Concurrency", "One chat request in flight per user. A parallel request returns <code>429 in_flight</code>."),
        ("Timeout", "A chat turn may take up to about 210 seconds. Configure client timeouts accordingly."),
        ("Quota", "Daily per-user limit, reset at midnight <code>Asia/Riyadh</code> time."),
        ("Language", "Arabic and English are supported. Send <code>locale</code> (<code>ar</code> / <code>en</code>) as a hint."),
    ],
    "s4_session_title": "Conversation sessions",
    "s4_session": ("Each response returns a <code>session_id</code>. Send it back with the next message to continue the "
                   "same conversation (follow-up questions, confirmations). Omit it to use the user's current session, "
                   "or call <code>DELETE /v1/session</code> to start a fresh conversation."),
    # Section 5
    "s5": "Endpoint reference",
    "s5_lead": "All endpoints below require the <code>employee</code> role.",
    "lbl_request": "Request body",
    "lbl_response": "Response",
    "lbl_example": "Example request",
    "lbl_status": "Status codes",
    "lbl_field": "Field", "lbl_type": "Type", "lbl_req": "Required", "lbl_desc": "Description",
    "lbl_code": "Code", "lbl_meaning": "Meaning",
    "yes": "Yes", "no": "No",
    "chat_title": "Send a chat message",
    "chat_desc": ("Sends the user's message and returns the complete turn as JSON. Add <code>?stream=false</code> "
                  "to receive a single JSON response."),
    "chat_fields": [
        ("message", "string", True, "The user's message. 1 – 2,000 characters."),
        ("session_id", "uuid | null", False, "Continue an existing conversation. Omit or <code>null</code> for the current session."),
        ("locale", "string | null", False, "Preferred reply language: <code>ar</code> or <code>en</code>."),
    ],
    "chat_resp_fields": [
        ("turn_id", "Unique id of this turn. Use it for feedback."),
        ("session_id", "Conversation id. Send it with the next message."),
        ("answer", "The assistant's reply text (Markdown allowed)."),
        ("outcome", "Result of the turn &mdash; see <i>Turn outcomes</i> in section 7."),
        ("remaining_quota", "Chat requests left today for this user."),
        ("confirmation", "Present when an action needs user approval; otherwise <code>null</code>."),
        ("sources / citations", "Agents used and document passages supporting the answer."),
        ("tool_calls, hops, latency_ms", "Diagnostics: agent calls made and processing time."),
    ],
    "chat_status": [
        ("200", "Turn completed. Inspect <code>outcome</code>."),
        ("400", "<code>invalid_request</code> &mdash; message missing or invalid."),
        ("401", "Missing, invalid or revoked API key."),
        ("429", "<code>quota_exceeded</code> or <code>in_flight</code>."),
    ],
    "confirm_title": "Confirming actions",
    "confirm_text": ("When an agent wants to perform an action (for example, open a ticket), the turn returns "
                     "<code>outcome: \"needs_confirmation\"</code> with a draft summary. Show it to the user. "
                     "To approve, send a follow-up message such as <code>yes</code>, <code>confirm</code>, "
                     "<code>نعم</code> or <code>موافق</code> in the same session within 10 minutes. "
                     "Any other message cancels the pending action."),
    "sse_title": "Stream a chat message (SSE)",
    "sse_desc": ("Same request body as above, but the response is a <code>text/event-stream</code>. "
                 "Display tokens as they arrive for a responsive user experience."),
    "sse_cols": ["Event", "Payload", "Description"],
    "sse_events": [
        ("status", "text, agent", "Progress update, e.g. which agent is being contacted."),
        ("token", "text", "A chunk of the answer. Append chunks in order."),
        ("confirmation", "action_id, agent, draft_summary", "An action awaits user approval."),
        ("done", "Same fields as the JSON response", "Final event. Contains the complete answer and metadata."),
        ("error", "code, message", "The turn failed. The stream ends after this event."),
    ],
    "sse_example": "Example stream",
    "session_title": "Reset the conversation",
    "session_desc": "Clears the user's current session and cancels any pending confirmation. The next message starts a new conversation.",
    "session_status": [("204", "Session cleared. No body."), ("401", "Unauthorized.")],
    "quota_title": "Get remaining quota",
    "quota_desc": "Returns today's chat usage for the user. <code>exempt: true</code> means the user has no limit.",
    "quota_status": [("200", "Quota returned."), ("401", "Unauthorized.")],
    "fb_title": "Submit feedback",
    "fb_desc": "Rates an answer or provides a correction. The turn must belong to the same user (same email).",
    "fb_fields": [
        ("turn_id", "uuid", True, "The <code>turn_id</code> from the chat response."),
        ("rating", "1 | -1 | null", False, "<code>1</code> = helpful, <code>-1</code> = not helpful."),
        ("comment", "string", False, "Free-text comment."),
        ("corrected_answer", "string", False, "The answer the user expected."),
        ("agent_name", "string", False, "Agent that produced the answer (from <code>sources</code>)."),
        ("answer_source", "string", False, "Value of <code>answer_source</code> from the chat response."),
    ],
    "fb_status": [
        ("201", "Feedback stored."),
        ("400", "<code>invalid_request</code> &mdash; missing <code>turn_id</code> or invalid rating."),
        ("404", "<code>turn_not_found</code> &mdash; the turn does not belong to this user."),
    ],
    "me_title": "Get requester identity",
    "me_desc": "Returns the identity and roles resolved from the API key and <code>X-User-Email</code>. Ideal as a health/credentials check.",
    "me_status": [("200", "Identity returned."), ("400", "<code>X-User-Email</code> missing."), ("401", "Unauthorized.")],
    # Section 6
    "s6": "Administration API",
    "s6_lead": ("These endpoints require the <code>assistant_admin</code> role. They mirror the Orchestrator console and are "
                "intended for platform automation, not end-user applications. <code>PUT</code> bodies use the same JSON "
                "shape returned by the matching <code>GET</code>."),
    "s6_cols": ["Method", "Path", "Purpose"],
    "s6_rows": [
        ("GET", "/admin/config", "Effective configuration (secrets redacted)."),
        ("POST", "/admin/reload", "Reload configuration from disk."),
        ("GET", "/admin/orchestrator", "Read orchestrator settings."),
        ("PUT", "/admin/orchestrator", "Update orchestrator settings."),
        ("GET", "/admin/models/available", "List available language models."),
        ("GET", "/admin/quotas", "Read quota rules."),
        ("PUT", "/admin/quotas", "Update quota rules."),
        ("GET", "/admin/prompt", "Read the system prompt."),
        ("PUT", "/admin/prompt", "Update the system prompt."),
        ("GET", "/admin/agents", "List all agents."),
        ("PUT", "/admin/agents", "Replace all agents."),
        ("GET", "/admin/agents/{name}", "Read one agent."),
        ("PUT", "/admin/agents/{name}", "Create or update one agent."),
        ("DELETE", "/admin/agents/{name}", "Delete one agent."),
        ("POST", "/admin/agents/{name}/test", "Test connectivity to an agent."),
        ("GET", "/admin/config/versions", "List saved configuration versions."),
        ("POST", "/admin/config/rollback/{version}", "Roll back to a configuration version."),
        ("POST", "/admin/routing-eval", "Run the routing evaluation suite."),
        ("GET", "/admin/api-keys", "List API keys (secrets are never returned)."),
        ("POST", "/admin/api-keys", "Create an API key."),
        ("DELETE", "/admin/api-keys/{id}", "Revoke an API key."),
        ("GET", "/admin/api-docs", "Machine-readable catalog with ready-to-use curl commands."),
    ],
    "keys_title": "API key management",
    "keys_create": "Create a key",
    "keys_create_fields": [
        ("name", "string", True, "Descriptive integration name."),
        ("roles", "string[]", False, "Roles to grant. Default: <code>employee</code> + <code>assistant_admin</code>."),
    ],
    "keys_create_note": "The full <code>token</code> is returned only in this response. Only its SHA-256 hash is stored.",
    "keys_revoke": "Revoke a key",
    "keys_revoke_note": "Revocation takes effect immediately; subsequent requests with that key receive <code>401</code>.",
    # Section 7
    "s7": "Errors",
    "s7_lead": "Errors use standard HTTP status codes with a JSON body describing the problem.",
    "s7_cols": ["Status", "Code / body", "Cause", "What to do"],
    "s7_rows": [
        ("400", "invalid_request", "Missing or invalid field.", "Fix the request; do not retry unchanged."),
        ("400", "X-User-Email required", "Email header missing.", "Send the end user's email."),
        ("401", "(empty)", "API key missing, invalid or revoked.", "Check the key; request a new one if revoked."),
        ("403", "(empty)", "Key lacks the required role.", "Use a key with <code>assistant_admin</code>."),
        ("404", "turn_not_found", "Turn not owned by this user.", "Use the same email that created the turn."),
        ("429", "quota_exceeded", "Daily limit reached.", "Inform the user; retry after reset."),
        ("429", "in_flight", "Another request is running for this user.", "Wait for it to finish, then retry."),
        ("5xx", "(varies)", "Server or agent failure.", "Retry with exponential back-off."),
    ],
    "s7_examples": "Error body examples",
    "s7_outcomes": "Turn outcomes",
    "s7_outcomes_lead": "A <code>200</code> response always includes an <code>outcome</code> field:",
    "s7_out_cols": ["Outcome", "Meaning", "Recommended handling"],
    "s7_out_rows": [
        ("answered", "The question was answered.", "Display <code>answer</code> and citations."),
        ("needs_confirmation", "An action awaits approval.", "Show the summary and ask the user to confirm."),
        ("needs_info", "More details are required.", "Display the question; send the user's reply."),
        ("out_of_scope", "Request is outside the assistant's scope.", "Display the polite reply as-is."),
        ("hop_limit", "Too many agent steps were needed.", "Ask the user to rephrase or split the request."),
        ("error", "An agent failed.", "Display the message; allow the user to retry."),
    ],
    # Section 8
    "s8": "Best practices & security",
    "s8_sec_title": "Security checklist",
    "s8_sec": [
        "Call the API from your <b>server</b> only. Never expose the API key to browsers or mobile apps.",
        "Send the email of the <b>authenticated</b> user from your own identity system; never trust a user-typed email.",
        "Use HTTPS for every request and keep keys in a secrets vault.",
        "Issue one key per integration with the minimum roles needed, and revoke keys that are no longer used.",
        "Rotate keys periodically: create the new key, deploy it, then revoke the old one.",
    ],
    "s8_rel_title": "Reliability",
    "s8_rel": [
        "Persist <code>session_id</code> per user to keep conversation context.",
        "Prevent double submission in your UI &mdash; only one request per user can run at a time.",
        "Use streaming (SSE) for chat interfaces; use <code>stream=false</code> for back-end integrations.",
        "Retry <code>5xx</code> responses with exponential back-off; do not retry <code>4xx</code> unchanged.",
        "Log <code>turn_id</code> with your own request id for end-to-end troubleshooting.",
    ],
    "s8_js": "JavaScript (Node.js 18+)",
    "s8_cs": "C# (.NET)",
    "s8_support_title": "Support",
    "s8_support": ("For API keys, base URLs or access issues, contact the Orchestrator platform administrator. "
                   "When reporting a problem, include the <code>turn_id</code>, the time of the request and the HTTP status received."),
    "header": "Orchestrator API · Developer Guide",
    "page_word": "Page",
}

AR = {
    "lang": "ar", "dir": "rtl", "page": "ar",
    "cover_kicker": "وثائق المطورين",
    "cover_title": "واجهة برمجة تطبيقات المنسّق",
    "cover_sub": "دليل التكامل للتطبيقات الخارجية",
    "cover_meta": [("الإصدار", VERSION), ("تاريخ النشر", DATE_AR), ("الفئة المستهدفة", "المطورون ومسؤولو التكامل")],
    "cover_lang": "النسخة العربية",
    "toc_title": "المحتويات",
    "toc": [
        ("1", "مقدمة", "ما هو المنسّق وكيف يعمل"),
        ("2", "البدء السريع", "المتطلبات، مفتاح الواجهة، وأول طلب"),
        ("3", "المصادقة والهوية", "الترويسات المطلوبة، الأدوار، وبريد مقدّم الطلب"),
        ("4", "الأعراف العامة", "العنوان الأساسي، الصيغ، الحدود، والجلسات"),
        ("5", "مرجع نقاط الوصول", "المحادثة، البث، الجلسة، الحصة، التقييم، الهوية"),
        ("6", "واجهة الإدارة", "الإعدادات، الوكلاء، وإدارة مفاتيح الواجهة"),
        ("7", "الأخطاء", "رموز حالة HTTP، أجسام الأخطاء، ونتائج الأدوار"),
        ("8", "أفضل الممارسات والأمان", "قائمة التحقق للإنتاج وأمثلة برمجية"),
    ],
    "s1": "مقدمة",
    "s1_lead": ("<b>المنسّق (Orchestrator)</b> هو بوابة الذكاء الاصطناعي من ثقة التي يعمل من خلالها "
                "<b>المساعد الوظيفي (Employee Assistant)</b>. يستقبل الطلب بلغة طبيعية، ويفهم المقصود منه، "
                "ثم يوجّهه إلى الوكيل المتخصص المناسب &mdash; مثل قاعدة معرفة السياسات أو نظام تذاكر الدعم الفني &mdash; "
                "ويعيد إجابة واحدة موحّدة مع مصادرها."),
    "s1_what_title": "ما الذي يمكنك بناؤه",
    "s1_what": [
        "دمج المساعد الوظيفي داخل البوابات والشبكات الداخلية وتطبيقات الجوال وقنوات المحادثة.",
        "طرح الأسئلة عن سياسات الشركة وإجراءاتها والحصول على إجابات موثّقة بالمصادر.",
        "تنفيذ إجراءات مثل فتح تذاكر الدعم الفني، مع تأكيد صريح من المستخدم.",
        "جمع تقييمات المستخدمين لتحسين جودة الإجابات باستمرار.",
        "أتمتة مهام الإدارة: الوكلاء، والتعليمات، والحصص، والإعدادات.",
    ],
    "s1_flow_title": "مسار الطلب",
    "s1_flow": [
        ("تطبيقك", "يرسل رسالة المستخدم مع مفتاح الواجهة وبريد المستخدم."),
        ("المنسّق", "يتحقق من الهوية، ويطبّق الحصص، ويحدد المقصد، ويختار الوكيل."),
        ("الوكلاء المتخصصون", "قاعدة المعرفة، والدعم الفني، وأي خدمات أخرى مُعدّة."),
        ("الاستجابة", "إجابة واحدة مع النتيجة والمصادر والاستشهادات وسياق الجلسة."),
    ],
    "s1_concepts_title": "المفاهيم الأساسية",
    "s1_concepts": [
        ("مفتاح الواجهة", "رمز سري (<code>orch_live_…</code>) يعرّف بتطبيقك المتكامل."),
        ("مقدّم الطلب", "المستخدم النهائي الذي تتصل نيابةً عنه، ويُعرَّف بالترويسة <code>X-User-Email</code>."),
        ("الدور (Turn)", "تبادل واحد من طلب واستجابة، ويُعرَّف بالمعرّف <code>turn_id</code>."),
        ("الجلسة", "سلسلة محادثة تحفظ السياق بين الأدوار، وتُعرَّف بالمعرّف <code>session_id</code>."),
        ("الوكيل", "خدمة خلفية يوجّه إليها المنسّق الطلب، مثل <code>knowledge</code> و<code>it_support</code>."),
        ("الحصة", "العدد اليومي المسموح به من طلبات المحادثة لكل مستخدم."),
    ],
    "s2": "البدء السريع",
    "s2_prereq_title": "المتطلبات",
    "s2_prereq": [
        "العنوان الأساسي لبيئة المنسّق (يزوّدك به مسؤول المنصة).",
        "مفتاح واجهة صادر لتطبيقك.",
        "البريد الإلكتروني للمستخدم النهائي الذي تتصل نيابةً عنه.",
    ],
    "s2_key_title": "الحصول على مفتاح الواجهة",
    "s2_key_steps": [
        "يسجّل مسؤول النظام الدخول إلى لوحة تحكم المنسّق.",
        "يفتح تبويب <b>API</b> ويختار <b>Generate key</b>.",
        "يُدخل اسم التكامل (مثل <i>بوابة الموارد البشرية</i>) والأدوار المطلوب منحها.",
        "ينسخ المفتاح فورًا &mdash; إذ لا يُعرض إلا مرة واحدة فقط.",
    ],
    "s2_key_note": ("تعامل مع مفتاح الواجهة كما تتعامل مع كلمة المرور. احفظه في خزنة أسرار أو في إعدادات الخادم، "
                    "ولا تضعه أبدًا في شيفرة المتصفح أو تطبيقات الجوال أو مستودع الشيفرة المصدرية."),
    "s2_quick_title": "أول طلب في ثلاث خطوات",
    "s2_step1": "اضبط متغيرات البيئة",
    "s2_step2": "تحقق من بيانات الاعتماد",
    "s2_step2_note": "تُعيد الاستجابة الناجحة الهوية التي سيستخدمها المنسّق لهذا المستخدم:",
    "s2_step3": "أرسل أول رسالة محادثة",
    "s3": "المصادقة والهوية",
    "s3_lead": ("يجب أن يتضمن كل طلب ترويستين: مفتاح الواجهة يوثّق <i>تطبيقك</i>، وترويسة البريد تعرّف "
                "<i>المستخدم النهائي</i>. يُرفض أي طلب ينقصه أيٌّ منهما."),
    "s3_headers_cols": ["الترويسة", "إلزامية", "الوصف"],
    "s3_headers": [
        ("Authorization", "نعم", "<code>Bearer &lt;api_key&gt;</code> &mdash; مفتاح التكامل، ويبدأ بالبادئة <code>orch_live_</code>."),
        ("X-User-Email", "نعم", "بريد المستخدم النهائي، ويصبح هوية مقدّم الطلب."),
        ("Content-Type", "مع الأجسام", "<code>application/json</code> في طلبات POST وPUT."),
        ("Accept", "اختيارية", "<code>text/event-stream</code> عند استخدام المحادثة بالبث."),
    ],
    "s3_identity_title": "كيف يُستخدم بريد مقدّم الطلب",
    "s3_identity": [
        "يصبح هو المعرّف <code>employee_id</code> للطلب.",
        "تُحتسب الجلسات والحصص اليومية وملكية التقييمات لكل بريد على حدة.",
        "تُسجَّل التغييرات الإدارية في سجل التدقيق باسم هذا البريد.",
        "أرسل دائمًا البريد الحقيقي للمستخدم المسجّل دخوله، ولا تستخدم بريدًا واحدًا لجميع المستخدمين.",
    ],
    "s3_roles_title": "الأدوار",
    "s3_roles_cols": ["الدور", "صلاحيات الوصول"],
    "s3_roles": [
        ("employee", "المحادثة، والمحادثة بالبث، وإعادة ضبط الجلسة، والحصة، والتقييم، و<code>/auth/me</code>. يُضاف دائمًا."),
        ("assistant_admin", "كل ما سبق، إضافةً إلى جميع نقاط <code>/admin/*</code> بما فيها إدارة مفاتيح الواجهة."),
    ],
    "s3_roles_note": ("المفاتيح التي تُنشأ دون تحديد أدوار تحصل على الدورين معًا. "
                      "لتكاملات المستخدمين النهائيين، اطلب مفتاحًا بدور <code>employee</code> فقط."),
    "s4": "الأعراف العامة",
    "s4_cols": ["الموضوع", "القاعدة"],
    "s4_rows": [
        ("العنوان الأساسي", "يُحدَّد لكل بيئة، مثل <code>https://orchestrator.your-company.com</code>. استخدم HTTPS في بيئة الإنتاج."),
        ("الصيغة", "أجسام الطلبات والاستجابات بصيغة JSON وترميز UTF-8، وأسماء الحقول بنمط <code>snake_case</code>."),
        ("المعرّفات", "المعرّفات <code>turn_id</code> و<code>session_id</code> ومعرّفات المفاتيح من نوع UUID."),
        ("التواريخ", "بصيغة ISO&nbsp;8601 مع فارق التوقيت، مثل <code>2026-12-03T09:41:27+00:00</code>."),
        ("طول الرسالة", "يمكن أن تحتوي رسالة المحادثة على 2,000 حرف كحد أقصى."),
        ("التزامن", "طلب محادثة واحد قيد التنفيذ لكل مستخدم، والطلب المتزامن يُعيد <code>429 in_flight</code>."),
        ("المهلة", "قد يستغرق دور المحادثة حتى 210 ثوانٍ تقريبًا، فاضبط مهلة العميل وفقًا لذلك."),
        ("الحصة", "حد يومي لكل مستخدم، يُعاد ضبطه عند منتصف الليل بتوقيت <code>Asia/Riyadh</code>."),
        ("اللغة", "تدعم الواجهة العربية والإنجليزية، ويمكن إرسال <code>locale</code> (<code>ar</code> / <code>en</code>) كتلميح."),
    ],
    "s4_session_title": "جلسات المحادثة",
    "s4_session": ("تُعيد كل استجابة المعرّف <code>session_id</code>. أرسله مع الرسالة التالية لمتابعة المحادثة نفسها "
                   "(الأسئلة اللاحقة والتأكيدات). إذا لم ترسله فستُستخدم الجلسة الحالية للمستخدم، "
                   "ولبدء محادثة جديدة استدعِ <code>DELETE /v1/session</code>."),
    "s5": "مرجع نقاط الوصول",
    "s5_lead": "تتطلب جميع نقاط الوصول التالية دور <code>employee</code>.",
    "lbl_request": "جسم الطلب",
    "lbl_response": "الاستجابة",
    "lbl_example": "مثال على الطلب",
    "lbl_status": "رموز الحالة",
    "lbl_field": "الحقل", "lbl_type": "النوع", "lbl_req": "إلزامي", "lbl_desc": "الوصف",
    "lbl_code": "الرمز", "lbl_meaning": "المعنى",
    "yes": "نعم", "no": "لا",
    "chat_title": "إرسال رسالة محادثة",
    "chat_desc": ("يرسل رسالة المستخدم ويُعيد الدور كاملًا بصيغة JSON. أضف <code>?stream=false</code> "
                  "للحصول على استجابة JSON واحدة."),
    "chat_fields": [
        ("message", "string", True, "رسالة المستخدم، من 1 إلى 2,000 حرف."),
        ("session_id", "uuid | null", False, "لمتابعة محادثة قائمة. اتركه فارغًا أو <code>null</code> لاستخدام الجلسة الحالية."),
        ("locale", "string | null", False, "لغة الرد المفضّلة: <code>ar</code> أو <code>en</code>."),
    ],
    "chat_resp_fields": [
        ("turn_id", "المعرّف الفريد لهذا الدور، ويُستخدم في التقييم."),
        ("session_id", "معرّف المحادثة، أرسله مع الرسالة التالية."),
        ("answer", "نص رد المساعد (قد يتضمن تنسيق Markdown)."),
        ("outcome", "نتيجة الدور &mdash; راجع <i>نتائج الأدوار</i> في القسم 7."),
        ("remaining_quota", "عدد طلبات المحادثة المتبقية اليوم لهذا المستخدم."),
        ("confirmation", "يظهر عندما يحتاج إجراء ما إلى موافقة المستخدم، وإلا فقيمته <code>null</code>."),
        ("sources / citations", "الوكلاء المستخدمون ومقاطع المستندات الداعمة للإجابة."),
        ("tool_calls, hops, latency_ms", "بيانات تشخيصية: استدعاءات الوكلاء وزمن المعالجة."),
    ],
    "chat_status": [
        ("200", "اكتمل الدور، تحقق من قيمة <code>outcome</code>."),
        ("400", "<code>invalid_request</code> &mdash; الرسالة مفقودة أو غير صالحة."),
        ("401", "مفتاح الواجهة مفقود أو غير صالح أو ملغى."),
        ("429", "<code>quota_exceeded</code> أو <code>in_flight</code>."),
    ],
    "confirm_title": "تأكيد الإجراءات",
    "confirm_text": ("عندما يريد أحد الوكلاء تنفيذ إجراء (مثل فتح تذكرة)، يُعيد الدور "
                     "<code>outcome: \"needs_confirmation\"</code> مع ملخص مبدئي. اعرضه على المستخدم، "
                     "وللموافقة أرسل رسالة لاحقة مثل <code>نعم</code> أو <code>موافق</code> أو <code>yes</code> "
                     "أو <code>confirm</code> في الجلسة نفسها خلال 10 دقائق. وأي رسالة أخرى تُلغي الإجراء المعلّق."),
    "sse_title": "المحادثة بالبث (SSE)",
    "sse_desc": ("جسم الطلب نفسه كما سبق، لكن الاستجابة تكون بصيغة <code>text/event-stream</code>. "
                 "اعرض أجزاء النص فور وصولها لتجربة استخدام أسرع."),
    "sse_cols": ["الحدث", "المحتوى", "الوصف"],
    "sse_events": [
        ("status", "text, agent", "تحديث للتقدّم، مثل اسم الوكيل الجاري الاتصال به."),
        ("token", "text", "جزء من الإجابة، تُضاف الأجزاء بالترتيب."),
        ("confirmation", "action_id, agent, draft_summary", "إجراء بانتظار موافقة المستخدم."),
        ("done", "حقول استجابة JSON نفسها", "الحدث الأخير، ويحتوي الإجابة الكاملة وبياناتها."),
        ("error", "code, message", "فشل الدور، وينتهي البث بعد هذا الحدث."),
    ],
    "sse_example": "مثال على البث",
    "session_title": "إعادة ضبط المحادثة",
    "session_desc": "يمسح الجلسة الحالية للمستخدم ويلغي أي تأكيد معلّق، فتبدأ الرسالة التالية محادثة جديدة.",
    "session_status": [("204", "تم مسح الجلسة، دون جسم استجابة."), ("401", "غير مصرّح.")],
    "quota_title": "الاستعلام عن الحصة المتبقية",
    "quota_desc": "يُعيد استهلاك المستخدم لطلبات المحادثة اليوم. القيمة <code>exempt: true</code> تعني أن المستخدم بلا حد.",
    "quota_status": [("200", "تم إرجاع الحصة."), ("401", "غير مصرّح.")],
    "fb_title": "إرسال تقييم",
    "fb_desc": "لتقييم إجابة أو تقديم تصحيح لها. يجب أن يكون الدور مملوكًا للمستخدم نفسه (البريد نفسه).",
    "fb_fields": [
        ("turn_id", "uuid", True, "قيمة <code>turn_id</code> من استجابة المحادثة."),
        ("rating", "1 | -1 | null", False, "<code>1</code> = مفيدة، <code>-1</code> = غير مفيدة."),
        ("comment", "string", False, "تعليق نصي حر."),
        ("corrected_answer", "string", False, "الإجابة التي كان المستخدم يتوقعها."),
        ("agent_name", "string", False, "الوكيل الذي أنتج الإجابة (من <code>sources</code>)."),
        ("answer_source", "string", False, "قيمة <code>answer_source</code> من استجابة المحادثة."),
    ],
    "fb_status": [
        ("201", "تم حفظ التقييم."),
        ("400", "<code>invalid_request</code> &mdash; المعرّف <code>turn_id</code> مفقود أو التقييم غير صالح."),
        ("404", "<code>turn_not_found</code> &mdash; الدور لا يخص هذا المستخدم."),
    ],
    "me_title": "الاستعلام عن هوية مقدّم الطلب",
    "me_desc": "يُعيد الهوية والأدوار المستخلصة من مفتاح الواجهة والترويسة <code>X-User-Email</code>، وهو مناسب لفحص صحة بيانات الاعتماد.",
    "me_status": [("200", "تم إرجاع الهوية."), ("400", "الترويسة <code>X-User-Email</code> مفقودة."), ("401", "غير مصرّح.")],
    "s6": "واجهة الإدارة",
    "s6_lead": ("تتطلب هذه النقاط دور <code>assistant_admin</code>، وهي تماثل وظائف لوحة تحكم المنسّق، "
                "ومخصصة لأتمتة المنصة لا لتطبيقات المستخدمين النهائيين. تستخدم أجسام طلبات <code>PUT</code> "
                "بنية JSON نفسها التي تُعيدها نقطة <code>GET</code> المقابلة."),
    "s6_cols": ["الطريقة", "المسار", "الغرض"],
    "s6_rows": [
        ("GET", "/admin/config", "الإعدادات الفعلية (مع إخفاء الأسرار)."),
        ("POST", "/admin/reload", "إعادة تحميل الإعدادات من القرص."),
        ("GET", "/admin/orchestrator", "قراءة إعدادات المنسّق."),
        ("PUT", "/admin/orchestrator", "تحديث إعدادات المنسّق."),
        ("GET", "/admin/models/available", "عرض نماذج اللغة المتاحة."),
        ("GET", "/admin/quotas", "قراءة قواعد الحصص."),
        ("PUT", "/admin/quotas", "تحديث قواعد الحصص."),
        ("GET", "/admin/prompt", "قراءة تعليمات النظام."),
        ("PUT", "/admin/prompt", "تحديث تعليمات النظام."),
        ("GET", "/admin/agents", "عرض جميع الوكلاء."),
        ("PUT", "/admin/agents", "استبدال جميع الوكلاء."),
        ("GET", "/admin/agents/{name}", "قراءة وكيل واحد."),
        ("PUT", "/admin/agents/{name}", "إنشاء وكيل أو تحديثه."),
        ("DELETE", "/admin/agents/{name}", "حذف وكيل."),
        ("POST", "/admin/agents/{name}/test", "اختبار الاتصال بوكيل."),
        ("GET", "/admin/config/versions", "عرض نسخ الإعدادات المحفوظة."),
        ("POST", "/admin/config/rollback/{version}", "الاسترجاع إلى نسخة إعدادات سابقة."),
        ("POST", "/admin/routing-eval", "تشغيل اختبارات تقييم التوجيه."),
        ("GET", "/admin/api-keys", "عرض مفاتيح الواجهة (دون إظهار الأسرار)."),
        ("POST", "/admin/api-keys", "إنشاء مفتاح واجهة."),
        ("DELETE", "/admin/api-keys/{id}", "إلغاء مفتاح واجهة."),
        ("GET", "/admin/api-docs", "فهرس قابل للقراءة آليًا مع أوامر curl جاهزة."),
    ],
    "keys_title": "إدارة مفاتيح الواجهة",
    "keys_create": "إنشاء مفتاح",
    "keys_create_fields": [
        ("name", "string", True, "اسم وصفي للتكامل."),
        ("roles", "string[]", False, "الأدوار الممنوحة. الافتراضي: <code>employee</code> و<code>assistant_admin</code>."),
    ],
    "keys_create_note": "لا يُعاد المفتاح الكامل <code>token</code> إلا في هذه الاستجابة، ولا يُخزَّن سوى بصمته SHA-256.",
    "keys_revoke": "إلغاء مفتاح",
    "keys_revoke_note": "يسري الإلغاء فورًا، وتحصل الطلبات اللاحقة بهذا المفتاح على الرمز <code>401</code>.",
    "s7": "الأخطاء",
    "s7_lead": "تستخدم الأخطاء رموز حالة HTTP القياسية مع جسم JSON يصف المشكلة.",
    "s7_cols": ["الحالة", "الرمز / الجسم", "السبب", "الإجراء المقترح"],
    "s7_rows": [
        ("400", "invalid_request", "حقل مفقود أو غير صالح.", "صحّح الطلب، ولا تُعد إرساله دون تعديل."),
        ("400", "X-User-Email required", "ترويسة البريد مفقودة.", "أرسل بريد المستخدم النهائي."),
        ("401", "(فارغ)", "المفتاح مفقود أو غير صالح أو ملغى.", "تحقق من المفتاح، واطلب مفتاحًا جديدًا إن أُلغي."),
        ("403", "(فارغ)", "المفتاح لا يملك الدور المطلوب.", "استخدم مفتاحًا بدور <code>assistant_admin</code>."),
        ("404", "turn_not_found", "الدور لا يخص هذا المستخدم.", "استخدم البريد نفسه الذي أنشأ الدور."),
        ("429", "quota_exceeded", "بلغ المستخدم الحد اليومي.", "أبلغ المستخدم، وأعد المحاولة بعد إعادة الضبط."),
        ("429", "in_flight", "طلب آخر قيد التنفيذ لهذا المستخدم.", "انتظر اكتماله ثم أعد المحاولة."),
        ("5xx", "(متغيّر)", "خطأ في الخادم أو الوكيل.", "أعد المحاولة مع تباعد زمني متزايد."),
    ],
    "s7_examples": "أمثلة على أجسام الأخطاء",
    "s7_outcomes": "نتائج الأدوار",
    "s7_outcomes_lead": "تتضمن كل استجابة <code>200</code> الحقل <code>outcome</code>:",
    "s7_out_cols": ["النتيجة", "المعنى", "المعالجة الموصى بها"],
    "s7_out_rows": [
        ("answered", "تمت الإجابة عن السؤال.", "اعرض <code>answer</code> والاستشهادات."),
        ("needs_confirmation", "إجراء بانتظار الموافقة.", "اعرض الملخص واطلب من المستخدم التأكيد."),
        ("needs_info", "يلزم مزيد من التفاصيل.", "اعرض السؤال وأرسل رد المستخدم."),
        ("out_of_scope", "الطلب خارج نطاق المساعد.", "اعرض الرد المهذب كما هو."),
        ("hop_limit", "تطلّب الطلب خطوات كثيرة.", "اطلب من المستخدم إعادة الصياغة أو تقسيم الطلب."),
        ("error", "فشل أحد الوكلاء.", "اعرض الرسالة واسمح للمستخدم بإعادة المحاولة."),
    ],
    "s8": "أفضل الممارسات والأمان",
    "s8_sec_title": "قائمة التحقق الأمنية",
    "s8_sec": [
        "استدعِ الواجهة من <b>الخادم</b> فقط، ولا تكشف مفتاح الواجهة للمتصفحات أو تطبيقات الجوال.",
        "أرسل بريد المستخدم <b>الموثَّق</b> من نظام الهوية لديك، ولا تعتمد على بريد يكتبه المستخدم.",
        "استخدم HTTPS في جميع الطلبات، واحفظ المفاتيح في خزنة أسرار.",
        "أصدر مفتاحًا مستقلًا لكل تكامل بأقل الأدوار اللازمة، وألغِ المفاتيح غير المستخدمة.",
        "دوّر المفاتيح دوريًا: أنشئ المفتاح الجديد، ثم انشره، ثم ألغِ المفتاح القديم.",
    ],
    "s8_rel_title": "الموثوقية",
    "s8_rel": [
        "احفظ المعرّف <code>session_id</code> لكل مستخدم للحفاظ على سياق المحادثة.",
        "امنع الإرسال المزدوج في واجهتك، إذ لا يُنفَّذ إلا طلب واحد لكل مستخدم في الوقت نفسه.",
        "استخدم البث (SSE) في واجهات المحادثة، و<code>stream=false</code> في التكاملات الخلفية.",
        "أعد محاولة استجابات <code>5xx</code> مع تباعد زمني متزايد، ولا تُعد طلبات <code>4xx</code> دون تعديل.",
        "سجّل المعرّف <code>turn_id</code> مع معرّف طلبك لتسهيل تتبّع المشكلات من البداية إلى النهاية.",
    ],
    "s8_js": "JavaScript (Node.js 18+)",
    "s8_cs": "C# (.NET)",
    "s8_support_title": "الدعم",
    "s8_support": ("لطلب مفاتيح الواجهة أو العناوين الأساسية أو حل مشكلات الوصول، تواصل مع مسؤول منصة المنسّق. "
                   "وعند الإبلاغ عن مشكلة، أرفق المعرّف <code>turn_id</code> ووقت الطلب ورمز حالة HTTP المستلم."),
    "header": "واجهة برمجة تطبيقات المنسّق · دليل المطورين",
    "page_word": "صفحة",
}

# --------------------------------------------------------------------------------------
# HTML building blocks
# --------------------------------------------------------------------------------------

BRAND_MARK = """<svg class="mark" viewBox="0 0 48 48" aria-hidden="true">
  <circle cx="24" cy="24" r="22" fill="#41d3b3"/>
  <circle cx="24" cy="24" r="11" fill="#0c2b6a"/>
  <circle cx="28" cy="20" r="4" fill="#ffffff"/>
</svg>"""


def code(text: str, title: str | None = None, lang: str = "") -> str:
    head = f'<div class="code-title"><span>{esc(title)}</span><em>{lang}</em></div>' if title else ""
    cls = "code long" if text.count("\n") > 18 else "code"
    return f'<div class="{cls}" dir="ltr">{head}<pre>{esc(text)}</pre></div>'


def method_badge(method: str) -> str:
    return f'<span class="m m-{method.lower()}">{method}</span>'


def table(cols: list[str], rows: list[tuple], cls: str = "") -> str:
    head = "".join(f"<th>{c}</th>" for c in cols)
    body = "".join("<tr>" + "".join(f"<td>{cell}</td>" for cell in row) + "</tr>" for row in rows)
    return f'<table class="{cls}"><thead><tr>{head}</tr></thead><tbody>{body}</tbody></table>'


def ltr(text: str) -> str:
    return f'<code dir="ltr">{esc(text)}</code>'


def fields_table(t: dict, fields: list[tuple]) -> str:
    rows = [(ltr(n), f'<span class="type" dir="ltr">{esc(ty)}</span>',
             f'<span class="req {"yes" if r else "no"}">{t["yes"] if r else t["no"]}</span>', d)
            for n, ty, r, d in fields]
    return table([t["lbl_field"], t["lbl_type"], t["lbl_req"], t["lbl_desc"]], rows, "fields")


def status_table(t: dict, rows: list[tuple]) -> str:
    return table([t["lbl_code"], t["lbl_meaning"]],
                 [(f'<span class="st st-{s[0]}">{s}</span>', m) for s, m in rows], "status")


def endpoint(method: str, path: str, title: str, desc: str, body: str) -> str:
    return f"""<section class="endpoint">
  <div class="ep-head"><div class="ep-route" dir="ltr">{method_badge(method)}<span class="path">{esc(path)}</span></div>
  <h3>{title}</h3></div>
  <p class="ep-desc">{desc}</p>
  {body}
</section>"""


def callout(kind: str, text: str) -> str:
    icon = {"info": "i", "warn": "!", "tip": "✓"}[kind]
    return f'<div class="callout {kind}"><span class="ci">{icon}</span><div>{text}</div></div>'


def h2(num: str, title: str, page_break: bool = True) -> str:
    cls = "sec break" if page_break else "sec"
    return f'<h2 class="{cls}"><span class="num">{num}</span>{title}</h2>'


def ul(items: list[str], cls: str = "") -> str:
    return f'<ul class="{cls}">' + "".join(f"<li>{i}</li>" for i in items) + "</ul>"


def ol(items: list[str]) -> str:
    return '<ol class="steps">' + "".join(f"<li>{i}</li>" for i in items) + "</ol>"


def cover(t: dict) -> str:
    meta = "".join(f"<div><span>{k}</span><b>{v}</b></div>" for k, v in t["cover_meta"])
    return f"""<section class="cover">
  <div class="cover-grid"></div>
  <div class="cover-top">
    <div class="brand">{BRAND_MARK}<div><div class="brand-name" dir="ltr">Employee <span>Assistant</span></div>
      <div class="brand-tag" dir="ltr">THIQAH orchestrator console</div></div></div>
    <div class="cover-lang">{t["cover_lang"]}</div>
  </div>
  <div class="cover-body">
    <div class="kicker">{t["cover_kicker"]}</div>
    <h1>{t["cover_title"]}</h1>
    <p class="cover-sub">{t["cover_sub"]}</p>
    <div class="cover-chips" dir="ltr"><span>REST</span><span>JSON</span><span>SSE</span><span>API&nbsp;Key</span></div>
  </div>
  <div class="cover-meta">{meta}</div>
</section>"""


def toc(t: dict) -> str:
    items = "".join(
        f'<li><span class="tn">{n}</span><div><b>{title}</b><small>{sub}</small></div></li>'
        for n, title, sub in t["toc"])
    return f'<section class="toc"><h2 class="toc-title">{t["toc_title"]}</h2><ol>{items}</ol></section>'


def flow(t: dict) -> str:
    steps = []
    for i, (name, desc) in enumerate(t["s1_flow"]):
        steps.append(f'<div class="fstep"><span class="fn">{i + 1}</span><b>{name}</b><p>{desc}</p></div>')
    arrow = '<div class="farrow">›</div>' if t["dir"] == "ltr" else '<div class="farrow">‹</div>'
    return '<div class="flow">' + arrow.join(steps) + "</div>"


def guide(t: dict) -> str:
    parts = [cover(t), f'<div class="doc" lang="{t["lang"]}" dir="{t["dir"]}">', toc(t)]

    # 1. Introduction
    concepts = "".join(f"<div class='concept'><b>{k}</b><p>{v}</p></div>" for k, v in t["s1_concepts"])
    parts += [
        h2("1", t["s1"]),
        f'<p class="lead">{t["s1_lead"]}</p>',
        f'<h3 class="sub">{t["s1_flow_title"]}</h3>', flow(t),
        f'<h3 class="sub">{t["s1_what_title"]}</h3>', ul(t["s1_what"], "checks"),
        f'<h3 class="sub">{t["s1_concepts_title"]}</h3>', f'<div class="concepts">{concepts}</div>',
    ]

    # 2. Getting started
    parts += [
        h2("2", t["s2"]),
        f'<h3 class="sub">{t["s2_prereq_title"]}</h3>', ul(t["s2_prereq"], "checks"),
        f'<h3 class="sub">{t["s2_key_title"]}</h3>', ol(t["s2_key_steps"]),
        callout("warn", t["s2_key_note"]),
        f'<h3 class="sub">{t["s2_quick_title"]}</h3>',
        f'<div class="qs"><div class="qs-h"><span>1</span>{t["s2_step1"]}</div>{code(ENV_SETUP, "Shell", "bash")}</div>',
        f'<div class="qs"><div class="qs-h"><span>2</span>{t["s2_step2"]}</div>{code(QUICK_ME, "GET /auth/me", "bash")}'
        f'<p class="note">{t["s2_step2_note"]}</p>{code(ME_RESPONSE, "200 OK", "json")}</div>',
        f'<div class="qs"><div class="qs-h"><span>3</span>{t["s2_step3"]}</div>{code(QUICK_CHAT, "POST /v1/chat", "bash")}</div>',
    ]

    # 3. Authentication
    parts += [
        h2("3", t["s3"]),
        f'<p class="lead">{t["s3_lead"]}</p>',
        table(t["s3_headers_cols"], [(ltr(h), r, d) for h, r, d in t["s3_headers"]], "kv"),
        code(HEADERS_SAMPLE, "HTTP headers", "http"),
        f'<h3 class="sub">{t["s3_identity_title"]}</h3>', ul(t["s3_identity"], "checks"),
        f'<h3 class="sub">{t["s3_roles_title"]}</h3>',
        table(t["s3_roles_cols"], [(ltr(r), d) for r, d in t["s3_roles"]], "kv"),
        callout("info", t["s3_roles_note"]),
        code(ERR_EMAIL, "400 — X-User-Email missing", "json"),
    ]

    # 4. Conventions
    parts += [
        h2("4", t["s4"]),
        table(t["s4_cols"], [(f"<b>{k}</b>", v) for k, v in t["s4_rows"]], "kv conv"),
        f'<h3 class="sub">{t["s4_session_title"]}</h3>',
        callout("tip", t["s4_session"]),
    ]

    # 5. Endpoint reference
    resp_fields = table([t["lbl_field"], t["lbl_desc"]], [(ltr(k), v) for k, v in t["chat_resp_fields"]], "fields")
    parts += [
        h2("5", t["s5"]),
        f'<p class="lead">{t["s5_lead"]}</p>',
        endpoint("POST", "/v1/chat?stream=false", t["chat_title"], t["chat_desc"],
                 f'<h4>{t["lbl_request"]}</h4>{fields_table(t, t["chat_fields"])}'
                 f'{code(CHAT_REQUEST, "Request body", "json")}'
                 f'<h4>{t["lbl_example"]}</h4>{code(QUICK_CHAT, "curl", "bash")}'
                 f'<h4>{t["lbl_response"]}</h4>{code(CHAT_RESPONSE, "200 OK", "json")}{resp_fields}'
                 f'<h4>{t["lbl_status"]}</h4>{status_table(t, t["chat_status"])}'),
        f'<div class="keep"><h3 class="sub">{t["confirm_title"]}</h3><p>{t["confirm_text"]}</p>'
        f'{code(CHAT_CONFIRM, "200 OK — needs_confirmation (excerpt)", "json")}</div>',
        endpoint("POST", "/v1/chat", t["sse_title"], t["sse_desc"],
                 f'{code(SSE_CURL, "curl", "bash")}'
                 + table(t["sse_cols"], [(ltr(e), f'<span dir="ltr">{p}</span>' if "," in p or p == "text" else p, d)
                                         for e, p, d in t["sse_events"]], "kv")
                 + f'<h4>{t["sse_example"]}</h4>{code(SSE_STREAM, "text/event-stream", "sse")}'),
        endpoint("DELETE", "/v1/session", t["session_title"], t["session_desc"],
                 f'<h4>{t["lbl_example"]}</h4>{code(SESSION_CURL, "curl", "bash")}'
                 f'<h4>{t["lbl_status"]}</h4>{status_table(t, t["session_status"])}'),
        endpoint("GET", "/v1/quota", t["quota_title"], t["quota_desc"],
                 f'<h4>{t["lbl_example"]}</h4>{code(QUOTA_CURL, "curl", "bash")}'
                 f'<h4>{t["lbl_response"]}</h4>{code(QUOTA_RESPONSE, "200 OK", "json")}'
                 f'<h4>{t["lbl_status"]}</h4>{status_table(t, t["quota_status"])}'),
        endpoint("POST", "/v1/feedback", t["fb_title"], t["fb_desc"],
                 f'<h4>{t["lbl_request"]}</h4>{fields_table(t, t["fb_fields"])}'
                 f'{code(FEEDBACK_REQUEST, "Request body", "json")}'
                 f'<h4>{t["lbl_response"]}</h4>{code(FEEDBACK_RESPONSE, "201 Created", "json")}'
                 f'<h4>{t["lbl_status"]}</h4>{status_table(t, t["fb_status"])}'),
        endpoint("GET", "/auth/me", t["me_title"], t["me_desc"],
                 f'<h4>{t["lbl_example"]}</h4>{code(QUICK_ME, "curl", "bash")}'
                 f'<h4>{t["lbl_response"]}</h4>{code(ME_RESPONSE, "200 OK", "json")}'
                 f'<h4>{t["lbl_status"]}</h4>{status_table(t, t["me_status"])}'),
    ]

    # 6. Administration
    admin_rows = [(method_badge(m), f'<code dir="ltr">{esc(p)}</code>', d) for m, p, d in t["s6_rows"]]
    parts += [
        h2("6", t["s6"]),
        f'<p class="lead">{t["s6_lead"]}</p>',
        table(t["s6_cols"], admin_rows, "admin"),
        f'<h3 class="sub">{t["keys_title"]}</h3>',
        endpoint("POST", "/admin/api-keys", t["keys_create"], t["keys_create_note"],
                 f'<h4>{t["lbl_request"]}</h4>{fields_table(t, t["keys_create_fields"])}'
                 f'<h4>{t["lbl_example"]}</h4>{code(KEY_CREATE_CURL, "curl", "bash")}'
                 f'<h4>{t["lbl_response"]}</h4>{code(KEY_CREATE_RESPONSE, "200 OK", "json")}'),
        endpoint("DELETE", "/admin/api-keys/{id}", t["keys_revoke"], t["keys_revoke_note"],
                 code(KEY_REVOKE_CURL, "curl", "bash")),
    ]

    # 7. Errors
    err_rows = [(f'<span class="st st-{s[0]}">{s}</span>', ltr(c) if c[0] != "(" else c, cause, todo)
                for s, c, cause, todo in t["s7_rows"]]
    parts += [
        h2("7", t["s7"]),
        f'<p class="lead">{t["s7_lead"]}</p>',
        table(t["s7_cols"], err_rows, "errors"),
        f'<h3 class="sub">{t["s7_examples"]}</h3>',
        '<div class="two">' + code(ERR_400, "400 Bad Request", "json") + code(ERR_429, "429 Too Many Requests", "json") + "</div>",
        f'<div class="keep"><h3 class="sub">{t["s7_outcomes"]}</h3><p>{t["s7_outcomes_lead"]}</p>'
        + table(t["s7_out_cols"], [(ltr(o), m, h) for o, m, h in t["s7_out_rows"]], "kv") + "</div>",
    ]

    # 8. Best practices
    parts += [
        h2("8", t["s8"]),
        f'<h3 class="sub">{t["s8_sec_title"]}</h3>', ul(t["s8_sec"], "shield"),
        f'<h3 class="sub">{t["s8_rel_title"]}</h3>', ul(t["s8_rel"], "checks"),
        f'<div class="keep">{code(JS_SAMPLE, t["s8_js"], "js")}</div>',
        f'<div class="keep">{code(CSHARP_SAMPLE, t["s8_cs"], "c#")}</div>',
        f'<div class="keep">' + callout("info", f'<b>{t["s8_support_title"]}</b><br>{t["s8_support"]}') + "</div>",
        "</div>",
    ]
    return f'<div class="edition ed-{t["page"]}" lang="{t["lang"]}" dir="{t["dir"]}">' + "\n".join(parts) + "</div>"


CSS = """
@font-face { font-family: Manrope; font-weight: 400; src: url('{F}/manrope-400.woff2'); }
@font-face { font-family: Manrope; font-weight: 500; src: url('{F}/manrope-500.woff2'); }
@font-face { font-family: Manrope; font-weight: 600; src: url('{F}/manrope-600.woff2'); }
@font-face { font-family: Manrope; font-weight: 700; src: url('{F}/manrope-700.woff2'); }
@font-face { font-family: 'Space Grotesk'; font-weight: 500; src: url('{F}/spacegrotesk-500.woff2'); }
@font-face { font-family: 'Space Grotesk'; font-weight: 600; src: url('{F}/spacegrotesk-600.woff2'); }
@font-face { font-family: 'Space Grotesk'; font-weight: 700; src: url('{F}/spacegrotesk-700.woff2'); }

:root {
  --navy: #0c2b6a; --navy-deep: #0b2558; --navy-mid: #143a82; --navy-card: #1c4189;
  --teal: #41d3b3; --teal-soft: #e3f8f3; --blue: #3e9cf8; --ink: #172036; --muted: #5b6785;
  --line: #dfe5f0; --bg-soft: #f4f7fc;
  --mono: 'SF Mono', Menlo, Consolas, monospace;
}

@page { size: A4; margin: 20mm 16mm 18mm 16mm; }
@page en {
  @top-left { content: "Orchestrator API · Developer Guide"; font: 600 8pt 'Helvetica Neue', Arial; color: #8a96b3; }
  @top-right { content: "THIQAH"; font: 700 8pt 'Helvetica Neue', Arial; color: #41d3b3; letter-spacing: 2pt; }
  @bottom-right { content: "Page " counter(page); font: 500 8pt 'Helvetica Neue', Arial; color: #8a96b3; }
  @bottom-left { content: "Employee Assistant · v1.0"; font: 500 8pt 'Helvetica Neue', Arial; color: #b3bdd3; }
}
@page ar {
  @top-right { content: "واجهة برمجة تطبيقات المنسّق · دليل المطورين"; font: 600 8pt 'SF Arabic', 'Geeza Pro'; color: #8a96b3; }
  @top-left { content: "THIQAH"; font: 700 8pt 'Helvetica Neue', Arial; color: #41d3b3; letter-spacing: 2pt; }
  @bottom-left { content: "صفحة " counter(page); font: 500 8pt 'SF Arabic', 'Geeza Pro'; color: #8a96b3; }
  @bottom-right { content: "Employee Assistant · v1.0"; font: 500 8pt 'Helvetica Neue', Arial; color: #b3bdd3; }
}
@page cover { margin: 0; }

* { box-sizing: border-box; }
html { -webkit-print-color-adjust: exact; print-color-adjust: exact; }
body { margin: 0; font-family: Manrope, sans-serif; font-size: 9.6pt; line-height: 1.6; color: var(--ink); }

.ed-en .doc { page: en; }
.ed-ar .doc { page: ar; }
.ed-ar { font-family: 'SF Arabic', 'Geeza Pro', Tahoma, sans-serif; font-size: 10.2pt; line-height: 1.85; }
.ed-ar h1, .ed-ar h2, .ed-ar h3, .ed-ar h4, .ed-ar .kicker, .ed-ar b { font-family: 'SF Arabic', 'Geeza Pro', sans-serif; }
.edition + .edition .cover { break-before: page; }

/* Cover */
.cover { page: cover; position: relative; height: 297mm; width: 210mm; overflow: hidden; color: #fff;
  background: radial-gradient(120% 80% at 85% 10%, #1c4189 0%, rgba(28,65,137,0) 60%),
              linear-gradient(160deg, #0c2b6a 0%, #0b2558 55%, #081c45 100%);
  padding: 22mm 20mm; display: flex; flex-direction: column; break-after: page; }
.cover-grid { position: absolute; inset: 0; opacity: .08;
  background-image: linear-gradient(#fff 1px, transparent 1px), linear-gradient(90deg, #fff 1px, transparent 1px);
  background-size: 14mm 14mm; }
.cover::after { content: ""; position: absolute; width: 150mm; height: 150mm; border-radius: 50%;
  right: -55mm; bottom: -45mm; border: 22mm solid rgba(65,211,179,.12); }
.ed-ar .cover::after { right: auto; left: -55mm; }
.cover > * { position: relative; z-index: 1; }
.cover-top { display: flex; justify-content: space-between; align-items: center; }
.brand { display: flex; align-items: center; gap: 4mm; }
.mark { width: 13mm; height: 13mm; }
.brand-name { font: 700 15pt 'Space Grotesk'; letter-spacing: -.2pt; }
.brand-name span { color: var(--teal); }
.brand-tag { font: 600 7pt Manrope; letter-spacing: 1.6pt; text-transform: uppercase; color: #9fb3dc; }
.cover-lang { font-size: 9pt; font-weight: 600; padding: 1.5mm 4mm; border: 1px solid rgba(255,255,255,.3); border-radius: 20mm; }
.cover-body { margin-top: auto; margin-bottom: auto; }
.kicker { font: 600 10pt Manrope; color: var(--teal); letter-spacing: 2pt; text-transform: uppercase; margin-bottom: 5mm; }
.ed-ar .kicker { letter-spacing: 0; font-size: 13pt; }
.cover h1 { font: 700 40pt/1.1 'Space Grotesk'; margin: 0 0 6mm; letter-spacing: -1pt; }
.ed-ar .cover h1 { font-size: 34pt; line-height: 1.35; letter-spacing: 0; font-weight: 700; }
.cover-sub { font-size: 14pt; color: #c6d3ee; margin: 0 0 10mm; max-width: 140mm; }
.cover-chips span { display: inline-block; margin-right: 2.5mm; padding: 1.4mm 4mm; border-radius: 2mm;
  background: rgba(65,211,179,.14); color: var(--teal); font: 600 8.5pt var(--mono); }
.ed-ar .cover-chips { text-align: right; }
.ed-ar .cover-chips span { margin: 0 0 0 2.5mm; }
.cover-meta { display: grid; grid-template-columns: repeat(3, 1fr); gap: 6mm; border-top: 1px solid rgba(255,255,255,.18); padding-top: 7mm; }
.cover-meta span { display: block; font-size: 8pt; color: #9fb3dc; text-transform: uppercase; letter-spacing: 1pt; }
.ed-ar .cover-meta span { text-transform: none; letter-spacing: 0; font-size: 9pt; }
.cover-meta b { font-size: 11pt; font-weight: 600; }

/* TOC */
.toc { break-after: page; padding-top: 6mm; }
.toc-title { font: 700 24pt 'Space Grotesk'; color: var(--navy); margin: 0 0 8mm; padding-bottom: 4mm; border-bottom: 3px solid var(--teal); }
.ed-ar .toc-title { font-family: 'SF Arabic', 'Geeza Pro'; }
.toc ol { list-style: none; padding: 0; margin: 0; }
.toc li { display: flex; align-items: center; gap: 5mm; padding: 4.2mm 0; border-bottom: 1px solid var(--line); }
.tn { flex: none; width: 10mm; height: 10mm; border-radius: 50%; background: var(--navy); color: #fff;
  display: grid; place-items: center; font: 700 11pt 'Space Grotesk'; }
.toc b { display: block; font-size: 12pt; color: var(--navy); }
.toc small { color: var(--muted); font-size: 9pt; }

/* Headings */
h2.sec { font: 700 20pt 'Space Grotesk'; color: var(--navy); margin: 0 0 6mm; padding-bottom: 3.5mm;
  border-bottom: 3px solid var(--teal); display: flex; align-items: center; gap: 4mm; }
h2.break { break-before: page; }
.ed-ar h2.sec { font-size: 19pt; }
.num { flex: none; width: 10mm; height: 10mm; border-radius: 2.5mm; background: var(--navy); color: var(--teal);
  display: grid; place-items: center; font: 700 13pt 'Space Grotesk'; }
h3.sub { font-size: 12.5pt; color: var(--navy-mid); margin: 7mm 0 3mm; break-after: avoid; }
h3.sub::before { content: ""; display: inline-block; width: 1.6mm; height: 4mm; background: var(--teal);
  border-radius: 1mm; margin-inline-end: 2.5mm; vertical-align: -0.5mm; }
.break-before { break-before: page; }
h4 { font-size: 9pt; text-transform: uppercase; letter-spacing: 1pt; color: var(--muted); margin: 5mm 0 2mm; break-after: avoid; }
.ed-ar h4 { text-transform: none; letter-spacing: 0; font-size: 10.5pt; color: var(--navy-mid); }
p { margin: 0 0 3mm; }
.lead { font-size: 10.6pt; color: #33405e; }
.ed-ar .lead { font-size: 11pt; }
b { font-weight: 700; }

/* Inline code */
code { font-family: var(--mono); font-size: .86em; background: #eef2fa; color: var(--navy-mid);
  padding: .2mm 1.2mm; border-radius: 1mm; direction: ltr; unicode-bidi: isolate; white-space: nowrap; }

/* Code blocks */
.code { background: #0b1d42; border-radius: 2.5mm; margin: 2mm 0 4mm; overflow: hidden; break-inside: avoid; text-align: left; }
.code.long { break-inside: auto; }
.code-title { break-after: avoid; display: flex; justify-content: space-between; padding: 1.8mm 4mm; background: #102a5c;
  font: 600 7.8pt Manrope; color: #9fb3dc; border-bottom: 1px solid rgba(255,255,255,.06); }
.code-title em { font-style: normal; color: var(--teal); text-transform: uppercase; letter-spacing: 1pt; }
.code pre { margin: 0; padding: 3.2mm 4mm; font: 7.9pt/1.55 var(--mono); color: #e3ebff; white-space: pre-wrap; word-break: break-word; }
.ed-ar .code-title span { font-family: 'SF Arabic', Manrope; }

/* Tables */
table { width: 100%; border-collapse: separate; border-spacing: 0; margin: 2mm 0 4mm; font-size: 8.8pt;
  border: 1px solid var(--line); border-radius: 2mm; overflow: hidden; }
.ed-ar table { font-size: 9.6pt; line-height: 1.55; }
thead th { background: var(--navy); color: #fff; font-weight: 600; text-align: start; padding: 2.2mm 3mm; font-size: 8.4pt; }
.ed-ar thead th { font-size: 9.4pt; }
tbody td { padding: 2.2mm 3mm; border-top: 1px solid var(--line); vertical-align: top; text-align: start; }
tbody tr:nth-child(even) td { background: var(--bg-soft); }
tr { break-inside: avoid; }
table.conv td:first-child { width: 28%; color: var(--navy); }
table.fields td:first-child { width: 24%; }
table.status td:first-child { width: 16%; }
table.admin td:first-child { width: 14%; }
table.admin td:nth-child(2) { width: 42%; }
.type { font: 7.8pt var(--mono); color: var(--muted); white-space: nowrap; unicode-bidi: isolate; }
.req { font-size: 7.8pt; font-weight: 700; padding: .4mm 2mm; border-radius: 3mm; }
.req.yes { background: #fde8e8; color: #b42318; } .req.no { background: #eef2fa; color: var(--muted); }

/* Method & status badges */
.m { display: inline-block; min-width: 14mm; text-align: center; font: 700 7.6pt var(--mono); color: #fff;
  padding: .7mm 2mm; border-radius: 1.2mm; letter-spacing: .4pt; }
.m-get { background: #3e9cf8; } .m-post { background: #1fb592; } .m-put { background: #e59a1a; } .m-delete { background: #e0464e; }
.st { font: 700 8.2pt var(--mono); padding: .4mm 2mm; border-radius: 1mm; unicode-bidi: isolate; direction: ltr; display: inline-block; }
.st-2 { background: #e3f8f3; color: #11866b; } .st-4 { background: #fff1e0; color: #b45309; } .st-5 { background: #fde8e8; color: #b42318; }

/* Endpoint card */
.endpoint { border: 1px solid var(--line); border-radius: 3mm; padding: 0 5mm 2mm; margin: 6mm 0; }
.ep-head { margin: 0 -5mm 4mm; padding: 4mm 5mm 3.5mm; background: linear-gradient(90deg, #f1f5fd, #fff);
  border-bottom: 1px solid var(--line); border-radius: 3mm 3mm 0 0; break-after: avoid; }
.ed-ar .ep-head { background: linear-gradient(270deg, #f1f5fd, #fff); }
.ep-route { display: flex; align-items: center; gap: 3mm; justify-content: flex-start; }
.ed-ar .ep-route { justify-content: flex-end; }
.path { font: 700 10.5pt var(--mono); color: var(--navy); }
.ep-head h3 { margin: 2mm 0 0; font-size: 12pt; color: var(--ink); }
.ep-desc { color: #3b4767; }

/* Callouts */
.callout { display: flex; gap: 3.5mm; padding: 3.5mm 4.5mm; border-radius: 2.5mm; margin: 3mm 0 5mm; break-inside: avoid; }
.callout .ci { flex: none; width: 6mm; height: 6mm; border-radius: 50%; display: grid; place-items: center;
  font: 700 9pt 'Space Grotesk'; color: #fff; margin-top: .6mm; }
.callout.info { background: #eaf3fe; border-inline-start: 1.2mm solid var(--blue); } .callout.info .ci { background: var(--blue); }
.callout.warn { background: #fff5e6; border-inline-start: 1.2mm solid #e59a1a; } .callout.warn .ci { background: #e59a1a; }
.callout.tip { background: var(--teal-soft); border-inline-start: 1.2mm solid var(--teal); } .callout.tip .ci { background: #1fb592; }

/* Lists */
ul, ol { margin: 0 0 4mm; padding-inline-start: 0; list-style: none; }
ul li, ol li { position: relative; padding-inline-start: 7mm; margin-bottom: 2mm; }
ul.checks li::before { content: "✓"; position: absolute; inset-inline-start: 0; top: 0; width: 4.6mm; height: 4.6mm;
  border-radius: 50%; background: var(--teal-soft); color: #11866b; font: 700 7.5pt Manrope; display: grid; place-items: center; margin-top: .6mm; }
ul.shield li::before { content: "!"; position: absolute; inset-inline-start: 0; top: 0; width: 4.6mm; height: 4.6mm;
  border-radius: 1.2mm; background: var(--navy); color: var(--teal); font: 700 7.5pt 'Space Grotesk'; display: grid; place-items: center; margin-top: .6mm; }
ol.steps { counter-reset: s; }
ol.steps li { counter-increment: s; padding-inline-start: 9mm; }
ol.steps li::before { content: counter(s); position: absolute; inset-inline-start: 0; top: 0; width: 6mm; height: 6mm; border-radius: 50%;
  background: var(--navy); color: #fff; font: 700 8pt 'Space Grotesk'; display: grid; place-items: center; }

/* Flow diagram */
.flow { display: flex; align-items: stretch; gap: 1.5mm; margin: 2mm 0 5mm; break-inside: avoid; }
.fstep { flex: 1; background: var(--navy); color: #fff; border-radius: 2.5mm; padding: 3.5mm; }
.fstep:nth-of-type(2) { background: var(--navy-mid); } .fstep:nth-of-type(3) { background: var(--navy-card); }
.fstep:last-child { background: var(--teal); color: var(--navy-deep); }
.fn { display: inline-grid; place-items: center; width: 5.5mm; height: 5.5mm; border-radius: 50%; background: rgba(255,255,255,.18);
  font: 700 8pt 'Space Grotesk'; margin-bottom: 2mm; }
.fstep b { display: block; font-size: 9.4pt; margin-bottom: 1mm; }
.fstep p { margin: 0; font-size: 7.9pt; line-height: 1.45; opacity: .9; }
.ed-ar .fstep p { font-size: 8.6pt; line-height: 1.7; }
.farrow { align-self: center; color: var(--teal); font: 700 16pt Manrope; }

/* Concepts grid */
.concepts { display: grid; grid-template-columns: 1fr 1fr 1fr; gap: 3mm; }
.concept { border: 1px solid var(--line); border-radius: 2.5mm; padding: 3mm 4mm; break-inside: avoid; border-top: 1mm solid var(--teal); }
.concept b { color: var(--navy); font-size: 10pt; }
.concept p { margin: 1mm 0 0; font-size: 8.8pt; color: #3b4767; }
.ed-ar .concept p { font-size: 9.6pt; }

/* Quick start */
.qs { border-inline-start: 2px dashed #c9d4ea; padding-inline-start: 6mm; margin: 0 0 3mm 3mm; }
.ed-ar .qs { margin: 0 3mm 3mm 0; }
.qs-h { break-after: avoid; font-weight: 700; color: var(--navy); font-size: 10.5pt; margin-bottom: 1mm; display: flex; align-items: center; gap: 3mm; }
.qs-h span { width: 7mm; height: 7mm; border-radius: 50%; background: var(--teal); color: var(--navy-deep);
  display: grid; place-items: center; font: 700 9pt 'Space Grotesk'; margin-inline-start: -9.6mm; }
.note { color: var(--muted); font-size: 9pt; }

.two { display: grid; grid-template-columns: 1fr 1fr; gap: 4mm; }
.keep { break-inside: avoid; }
"""


def build_html() -> str:
    css = CSS.replace("{F}", FONTS)
    return f"""<!doctype html>
<html lang="en"><head><meta charset="utf-8"><title>Orchestrator API — Developer Guide</title>
<style>{css}</style></head>
<body>
{guide(EN)}
{guide(AR)}
</body></html>"""


def main() -> int:
    HTML_PATH.write_text(build_html(), encoding="utf-8")
    cmd = [
        CHROME, "--headless=new", "--disable-gpu", "--no-pdf-header-footer",
        "--allow-file-access-from-files", "--virtual-time-budget=4000",
        f"--print-to-pdf={PDF_PATH}", HTML_PATH.as_uri(),
    ]
    result = subprocess.run(cmd, capture_output=True, text=True, timeout=180)
    if result.returncode != 0 or not PDF_PATH.exists():
        print(result.stderr, file=sys.stderr)
        return 1
    if PUBLISH_PDF.parent.exists():
        shutil.copy2(PDF_PATH, PUBLISH_PDF)
    print(f"HTML: {HTML_PATH}\nPDF:  {PDF_PATH}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
