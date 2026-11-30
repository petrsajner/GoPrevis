# AI Director model selection record

GoPrevis 0.26.0, 30 November 2026. The requested change is to implement four named featured models, a small economy group and a searchable custom model directory. The user specifically chose Gemini 3.8 Flash for the economy group. OpenRouter remains the primary provider. Direct OpenAI and Google connections are supported for existing users. The planning, rehearsal, review and scene-commit workflow shares one selected connection.

| Area reviewed | Decision and evidence |
| --- | --- |
| Model selection and processing tiers | Use the provider's interactive model IDs, validate image input and tool calling in the public directory, and exclude batch-only variants. Display the model name for selection and keep its canonical ID for requests. |
| New shots, edits and resuming | Use a stable profile for new planning requests. A saved session contains its own provider and model for Resume. Previously saved custom selections and direct connection choices retain their identities. |
| Integration, naming and API routes | OpenRouter uses chat completions with tools. The direct OpenAI path already uses Responses. Native Google uses its own request format. This change concerns selection and provider metadata. Agent instructions and their filenames belong to the existing planning implementation. |
| Streaming, WebSockets, assistant message phases and verbosity | Catalog browsing performs an ordinary GET. Generation continues through AiDirectorClient's existing multi-request planning loop. These transport and output presentation features do not determine which model is selected. |
| Privacy, retention and data residency | The catalog request uses public model metadata. Local settings hold model preferences. Generation uses the established provider credential flow and existing settings. No new retention or residency requirement was specified. |
| Prompt cache keys, extended retention, explicit breakpoints and diagnostics | The picker sends no prompt. Model selection does not require a cache-policy change. |
| State management, instruction persistence, context compaction and reasoning preservation | AiGenerationSession retains drafts, messages, original connection and review state. Model selection changes do not rewrite a session's conversation or trigger a new model request. |
| Reasoning effort, encrypted reasoning, summaries and preambles | Preserve the quality default of High reasoning on supported routes. Reuse the existing transport-specific response and reasoning handling. Only send model options the selected route supports. |
| Maximum output and accounting | Read available model limits/prices from OpenRouter metadata. Use provider-reported usage where supplied. A catalog entry describes the model; an account's access, endpoint routing and actual billing are established by the provider. |
| Structured outputs, tool choice, search, parallel and programmatic calls, tool interfaces | Planning and visual rehearsal require tools and vision. Restrict the browser to compatible interactive models. Existing tool schemas and execution semantics are shared across selections. |

Verification uses the public OpenRouter catalog, offline and network-failure fixtures, preference migration, provider request payloads and the actual Godot selection controls. The build-specific results are in VALIDATION.md. No paid scene-generation request is required for this change.

[OpenRouter public model directory](https://openrouter.ai/api/v1/models) · [OpenRouter model API](https://openrouter.ai/docs/api/api-reference/models/list-all-models-and-their-properties) · [OpenAI GPT-6.2 Sol](https://developers.openai.com/api/docs/models/gpt-6.2-sol)
