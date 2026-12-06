Thiqah Self-Service — third-party agent pack
Client: orch
Base URL: http://localhost:5135
Key prefix: thai_live_8c…
Roles: Employee, Manager, Agent
Required: pass user.email on every chat call (no default email)

--- Verify ---
curl -s "http://localhost:5135/api/v1/agent/me" \
  -H "X-Api-Key: thai_live_8ce689d370ce26e4917679e1cf4fc6ae547c6264c851165ff0a4a6e47ea707c5"

--- Chat (first turn) ---
curl -s "http://localhost:5135/api/v1/agent/chat" \
  -H "Content-Type: application/json" \
  -H "X-Api-Key: thai_live_8ce689d370ce26e4917679e1cf4fc6ae547c6264c851165ff0a4a6e47ea707c5" \
  -d '{
    "message": "list all services",
    "conversationId": null,  "user": {
      "email": "employee@thiqah.sa",
      "name": "Employee Name",
      "externalId": "emp-1042"
    }
  }'

--- Chat (follow-up) ---
curl -s "http://localhost:5135/api/v1/agent/chat" \
  -H "Content-Type: application/json" \
  -H "X-Api-Key: thai_live_8ce689d370ce26e4917679e1cf4fc6ae547c6264c851165ff0a4a6e47ea707c5" \
  -d '{
    "message": "list all services",
    "conversationId": "PASTE_CONVERSATION_ID_FROM_PREVIOUS_RESPONSE",  "user": {
      "email": "employee@thiqah.sa",
      "name": "Employee Name",
      "externalId": "emp-1042"
    }
  }'

--- Python ---
import requests

API = "http://localhost:5135"
KEY = "thai_live_8ce689d370ce26e4917679e1cf4fc6ae547c6264c851165ff0a4a6e47ea707c5"
headers = {"X-Api-Key": KEY, "Content-Type": "application/json"}

def chat(message, conversation_id=None):
    payload = {
        "message": message,
        "conversationId": conversation_id,
        "user": {
            "email": "employee@thiqah.sa",
            "name": "Employee Name",
            "externalId": "emp-1042",
        },
    }
    r = requests.post(f"{API}/api/v1/agent/chat", headers=headers, json=payload, timeout=120)
    r.raise_for_status()
    return r.json()

first = chat("list all services")
print(first["answer"])
follow = chat("3", first["conversationId"])
print(follow["answer"])

Docs: docs/Third-Party-Agent-Integration.md