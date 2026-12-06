# All Knowledge API — RAGER Third-party API

Third-party chat with the RAGER agent (categories, ask, answer, sessions). Use ragCollection=all (knowledge-api) to search every document across all categories.

## Base URL

```
http://localhost:5080/v1/exposures/knowledge-api
```

## Auth

```http
Authorization: Bearer <API_TOKEN>
Content-Type: application/json
```

Alternate: `X-Api-Key: <API_TOKEN>`

## Endpoints

### GET http://localhost:5080/v1/exposures/knowledge-api/categories

List categories the app can offer the user

**Response fields**

| Field | Type | Required | Description |
|-------|------|----------|-------------|
| `[].name` | string | Yes | Display name |
| `[].slug` | string | Yes | Pass this as category in /ask |
| `[].description` | string | No | Optional help text |
| `[].documentCount` | number | Yes | How many docs in this category |

### POST http://localhost:5080/v1/exposures/knowledge-api/ask

Send a question and receive the agent answer

**Request fields**

| Field | Type | Required | Description |
|-------|------|----------|-------------|
| `question` | string | Yes | User question (max 16000 chars) |
| `category` | string | No | Category slug from GET /categories. If omitted, API default category is used. |
| `sessionId` | uuid | No | Pass previous sessionId to continue the same conversation. |
| `email` | string | No | Consumer email if X-Consumer-Email header is not set (header preferred). |

**Request body example**

```json
{
  "question": "What is the password policy?",
  "category": "policies",
  "sessionId": null,
  "email": "user@company.com"
}
```

**Response fields**

| Field | Type | Required | Description |
|-------|------|----------|-------------|
| `sessionId` | uuid | Yes | Conversation id — reuse in next /ask |
| `messageId` | uuid | Yes | Id of this answer message |
| `category` | string | Yes | Category used for RAG |
| `question` | string | Yes | Echo of the question |
| `answer` | string | Yes | Agent answer text |
| `consumerEmail` | string | Yes | Echo of the consumer email |
| `citations` | array | Yes | Source chunks used (may be empty) |
| `citations[].documentId` | uuid | No | Source document id |
| `citations[].fileName` | string | No | Source file name |
| `citations[].chunkIndex` | number | No | Chunk number in the file |
| `citations[].snippet` | string | No | Short excerpt |
| `citations[].score` | number | No | Relevance score |

### GET http://localhost:5080/v1/exposures/knowledge-api/sessions/{sessionId}

Retrieve a conversation (questions + answers)

**Request fields**

| Field | Type | Required | Description |
|-------|------|----------|-------------|
| `sessionId` | uuid (path) | Yes | Session id returned by /ask |

**Response fields**

| Field | Type | Required | Description |
|-------|------|----------|-------------|
| `sessionId` | uuid | Yes | Conversation id |
| `title` | string | Yes | Session title |
| `messages` | array | Yes | Ordered Q&A messages |
| `messages[].role` | string | Yes | user | assistant |
| `messages[].content` | string | Yes | Message text |
| `messages[].citations` | array | No | Present on assistant messages |

### GET http://localhost:5080/v1/exposures/knowledge-api/health

Health check

### GET http://localhost:5080/v1/exposures/knowledge-api/openapi.json

OpenAPI document for integrators

## Curl examples

### List categories

```bash
curl 'http://localhost:5080/v1/exposures/knowledge-api/categories' -H 'Authorization: Bearer <api_key>' -H 'X-Consumer-Email: user@company.com'
```

### Ask a question

```bash
curl -X POST 'http://localhost:5080/v1/exposures/knowledge-api/ask' -H 'Authorization: Bearer <api_key>' -H 'X-Consumer-Email: user@company.com' -H 'Content-Type: application/json' -d '{"question":"What is the password policy?","category":"policies","email":"user@company.com"}'
```

### Continue conversation

```bash
curl -X POST 'http://localhost:5080/v1/exposures/knowledge-api/ask' -H 'Authorization: Bearer <api_key>' -H 'X-Consumer-Email: user@company.com' -H 'Content-Type: application/json' -d '{"question":"Give more detail","category":"policies","sessionId":"<sessionId from previous answer>","email":"user@company.com"}'
```

### Get session history

```bash
curl 'http://localhost:5080/v1/exposures/knowledge-api/sessions/<sessionId>' -H 'Authorization: Bearer <api_key>' -H 'X-Consumer-Email: user@company.com'
```

### OpenAPI

http://localhost:5080/v1/exposures/knowledge-api/openapi.json

---
Generated for local/dev sharing. Base: http://localhost:5080