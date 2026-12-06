using System.Text.RegularExpressions;
using Orchestrator.Core.Configuration;
using Orchestrator.Core.Sessions;

namespace Orchestrator.Core.Routing;

public enum IntentKind
{
    Clear,
    Ambiguous,
    None
}

public sealed record IntentDecision(
    IntentKind Kind,
    AgentOptions? Agent,
    int TicketScore,
    int KnowledgeScore);

/// <summary>
/// Deterministic routing helpers when the router LLM fails to emit a tool call,
/// sticky-session continuation, and ask-the-user clarification when intent is unclear.
/// </summary>
public static class AgentIntentMatcher
{
    public const string ClarificationPrompt =
        """
        I want to route you correctly. Are you:

        1) Raising or continuing a **support ticket**
        2) Asking about something in the **knowledge base / documents**

        Reply with **1** or **2**.

        ---
        أريد توجيه طلبك بشكل صحيح. هل تريد:

        1) فتح أو متابعة **تذكرة دعم**
        2) السؤال من **قاعدة المعرفة / الوثائق**

        أجب بـ **1** أو **2**.
        """;

    private static readonly Regex WizardOption = new(
        @"^\s*\d{1,3}([.)]\s*\d{1,3})?\s*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly string[] TicketHints =
    [
        "ticket", "tickets", "laptop", "network", "wifi", "printer", "vpn",
        "freezing", "freeze", "frozen", "broken", "outage", "incident", "raise a ticket",
        "service request", "hardware", "password reset",
        "تذكرة", "بلاغ", "عطل", "لابتوب", "اللاب", "لاب", "شبكة",
        "فريز", "يتجمد", "تجمد", "معلق", "مشكلة", "ما يشتغل", "لا يعمل"
    ];

    private static readonly string[] KnowledgeHints =
    [
        "policy", "policies", "procedure", "handbook", "remote work", "leave policy",
        "guideline", "document", "documents", "knowledge", "rag", "pdf", "manual",
        "what is", "what are", "how do we", "according to", "from the docs", "define", "definition",
        "meaning of", "explain",
        "سياسة", "سياسات", "إجراء", "وثيقة", "مستند", "دليل", "معرفة",
        "تعريف", "ما هو", "ما هي", "ما معنى", "معنى", "مفهوم", "شرح", "ما تعريف",
        "الفرق", "فرق بين", "مقارنة", "وضح", "difference", "compare", "versus", " vs "
    ];

    private static readonly string[] HrHints =
    [
        "leave", "vacation", "salary", "certificate", "hr ", "letter", "balance",
        "إجازة", "راتب", "شهادة"
    ];

    private static readonly string[] CancelWords =
    [
        "cancel", "stop", "nevermind", "never mind", "start over",
        "إلغاء", "الغاء", "وقف"
    ];

    private static readonly string[] TicketChoiceWords =
    [
        "1", "ticket", "tickets", "support", "تذكرة", "بلاغ", "دعم"
    ];

    private static readonly string[] KnowledgeChoiceWords =
    [
        "2", "knowledge", "document", "documents", "policy", "rag",
        "معرفة", "وثيقة", "وثائق", "سياسة", "دليل"
    ];

    public static IntentDecision Resolve(
        string message,
        IReadOnlyList<AgentOptions> agents,
        string? activeAgentName = null)
    {
        if (agents.Count == 0 || string.IsNullOrWhiteSpace(message))
            return new IntentDecision(IntentKind.None, null, 0, 0);

        var text = message.Trim().ToLowerInvariant();
        var tickets = FindTickets(agents);
        var knowledge = FindKnowledge(agents);
        var ticketScore = tickets is null ? 0 : Score(tickets, text);
        var knowledgeScore = knowledge is null ? 0 : Score(knowledge, text);

        // Both specialized intents are competing → ask the user.
        if (tickets is not null &&
            knowledge is not null &&
            ticketScore >= 2 &&
            knowledgeScore >= 2 &&
            Math.Abs(ticketScore - knowledgeScore) < 2)
        {
            return new IntentDecision(IntentKind.Ambiguous, null, ticketScore, knowledgeScore);
        }

        // Sticky tickets + mixed signals (also looks like knowledge) → ask.
        if (tickets is not null &&
            knowledge is not null &&
            string.Equals(activeAgentName, tickets.Name, StringComparison.OrdinalIgnoreCase) &&
            LooksLikeQuestion(message) &&
            knowledgeScore >= 2 &&
            ticketScore >= 1 &&
            !ShouldContinueSticky(message, [], activeAgentName: null))
        {
            return new IntentDecision(IntentKind.Ambiguous, null, ticketScore, knowledgeScore);
        }

        // Sticky knowledge + ticket signal that isn't a clear win → ask (don't silently switch).
        if (tickets is not null &&
            knowledge is not null &&
            IsKnowledgeAgent(activeAgentName) &&
            ticketScore >= 2 &&
            knowledgeScore >= 1 &&
            Math.Abs(ticketScore - knowledgeScore) < 3)
        {
            return new IntentDecision(IntentKind.Ambiguous, null, ticketScore, knowledgeScore);
        }

        AgentOptions? best = null;
        var bestScore = 0;
        var second = 0;
        foreach (var agent in agents)
        {
            var score = Score(agent, text);
            if (score > bestScore)
            {
                second = bestScore;
                bestScore = score;
                best = agent;
            }
            else if (score > second)
            {
                second = score;
            }
        }

        if (best is not null && bestScore >= 2 && bestScore >= second + 2)
            return new IntentDecision(IntentKind.Clear, best, ticketScore, knowledgeScore);

        var defaultKnowledge = DefaultKnowledgeIfQuestion(message, agents, best, bestScore);
        if (defaultKnowledge is not null)
            return new IntentDecision(IntentKind.Clear, defaultKnowledge, ticketScore, knowledgeScore);

        // Sticky knowledge with no real ticket signal → continue sticky (do not re-ask).
        if (IsKnowledgeAgent(activeAgentName) && ticketScore < 2)
            return new IntentDecision(IntentKind.None, null, ticketScore, knowledgeScore);

        // Sticky tickets with no real knowledge signal → continue sticky.
        if (tickets is not null &&
            string.Equals(activeAgentName, tickets.Name, StringComparison.OrdinalIgnoreCase) &&
            knowledgeScore < 2)
            return new IntentDecision(IntentKind.None, null, ticketScore, knowledgeScore);

        // New / unclear session with both agents available → ask instead of guessing.
        if (tickets is not null &&
            knowledge is not null &&
            string.IsNullOrWhiteSpace(activeAgentName) &&
            message.Trim().Length >= 6 &&
            !IsTrivialChitchat(message) &&
            (ticketScore >= 1 || knowledgeScore >= 1 || LooksLikeQuestion(message)))
        {
            return new IntentDecision(IntentKind.Ambiguous, null, ticketScore, knowledgeScore);
        }

        return new IntentDecision(IntentKind.None, null, ticketScore, knowledgeScore);
    }

    public static AgentOptions? Match(string message, IReadOnlyList<AgentOptions> agents)
    {
        var decision = Resolve(message, agents);
        return decision.Kind == IntentKind.Clear ? decision.Agent : null;
    }

    public static AgentOptions? ParseIntentChoice(string message, IReadOnlyList<AgentOptions> agents)
    {
        if (string.IsNullOrWhiteSpace(message) || agents.Count == 0)
            return null;

        var t = message.Trim().ToLowerInvariant();
        var tickets = FindTickets(agents);
        var knowledge = FindKnowledge(agents);

        if (t is "1" or "١")
            return tickets;
        if (t is "2" or "٢")
            return knowledge;

        if (tickets is not null &&
            TicketChoiceWords.Any(w => w is not "1" &&
                                       (t.Equals(w, StringComparison.Ordinal) ||
                                        t.Contains(w, StringComparison.Ordinal))))
            return tickets;

        if (knowledge is not null &&
            KnowledgeChoiceWords.Any(w => w is not "2" &&
                                          (t.Equals(w, StringComparison.Ordinal) ||
                                           t.Contains(w, StringComparison.Ordinal))))
            return knowledge;

        return null;
    }

    public static AgentOptions? DefaultKnowledgeIfQuestion(
        string message,
        IReadOnlyList<AgentOptions> agents,
        AgentOptions? scoredBest = null,
        int scoredBestScore = 0)
    {
        if (!LooksLikeQuestion(message))
            return null;

        if (scoredBest is not null &&
            scoredBestScore >= 2 &&
            IsSpecializedAgent(scoredBest.Name))
            return null;

        return FindKnowledge(agents);
    }

    private static bool IsSpecializedAgent(string name) =>
        name is "tickets" or "ticket" or "hr";

    private static bool LooksLikeQuestion(string message)
    {
        var t = message.Trim();
        if (t.Length < 3)
            return false;

        if (t.Contains('?', StringComparison.Ordinal) || t.Contains('؟', StringComparison.Ordinal))
            return true;

        var lower = t.ToLowerInvariant();
        if (lower.StartsWith("what ", StringComparison.Ordinal) ||
            lower.StartsWith("how ", StringComparison.Ordinal) ||
            lower.StartsWith("why ", StringComparison.Ordinal) ||
            lower.StartsWith("when ", StringComparison.Ordinal) ||
            lower.StartsWith("where ", StringComparison.Ordinal) ||
            lower.StartsWith("who ", StringComparison.Ordinal) ||
            lower.StartsWith("define ", StringComparison.Ordinal) ||
            lower.StartsWith("explain ", StringComparison.Ordinal) ||
            lower.StartsWith("ما ", StringComparison.Ordinal) ||
            lower.StartsWith("ماذا ", StringComparison.Ordinal) ||
            lower.StartsWith("كيف ", StringComparison.Ordinal) ||
            lower.StartsWith("لماذا ", StringComparison.Ordinal) ||
            lower.StartsWith("متى ", StringComparison.Ordinal) ||
            lower.StartsWith("أين ", StringComparison.Ordinal) ||
            lower.StartsWith("اين ", StringComparison.Ordinal) ||
            lower.StartsWith("من هو", StringComparison.Ordinal) ||
            lower.StartsWith("من هي", StringComparison.Ordinal) ||
            lower.StartsWith("الفرق", StringComparison.Ordinal) ||
            lower.StartsWith("فرق ", StringComparison.Ordinal) ||
            lower.Contains("تعريف", StringComparison.Ordinal) ||
            lower.Contains("معنى", StringComparison.Ordinal) ||
            lower.Contains("مفهوم", StringComparison.Ordinal) ||
            lower.Contains("الفرق بين", StringComparison.Ordinal) ||
            lower.Contains("فرق بين", StringComparison.Ordinal) ||
            lower.Contains("difference between", StringComparison.Ordinal) ||
            lower.Contains("compare ", StringComparison.Ordinal))
            return true;

        return false;
    }

    private static bool IsTrivialChitchat(string message)
    {
        var t = message.Trim().ToLowerInvariant();
        return t is "hi" or "hello" or "hey" or "thanks" or "thank you" or "ok" or "okay" or
               "lol" or "مرحبا" or "السلام عليكم" or "شكرا" or "شكراً";
    }

    public static bool IsKnowledgeAgent(string? name) =>
        name is "knowledge" or "policies" or "policy" or "rag" or "docs";

    /// <summary>
    /// Meta requests about the previous assistant answer (translate / summarize / rephrase).
    /// These must not be sent to RAG — sticky knowledge invents junk (e.g. Chinese glyphs).
    /// </summary>
    public static bool IsConversationRewrite(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return false;

        var t = message.Trim().ToLowerInvariant();
        if (t.Length < 4)
            return false;

        if (t.Contains("translate", StringComparison.Ordinal) ||
            t.Contains("translation", StringComparison.Ordinal) ||
            t.Contains("ترجم", StringComparison.Ordinal))
            return true;

        if (t.Contains("into arabic", StringComparison.Ordinal) ||
            t.Contains("in arabic", StringComparison.Ordinal) ||
            t.Contains("to arabic", StringComparison.Ordinal) ||
            t.Contains("بالعربية", StringComparison.Ordinal) ||
            t.Contains("الى العربية", StringComparison.Ordinal) ||
            t.Contains("إلى العربية", StringComparison.Ordinal) ||
            t.Contains("بالعربي", StringComparison.Ordinal))
            return true;

        if ((t.Contains("summarize", StringComparison.Ordinal) ||
             t.Contains("rephrase", StringComparison.Ordinal) ||
             t.Contains("rewrite", StringComparison.Ordinal) ||
             t.Contains("لخّص", StringComparison.Ordinal) ||
             t.Contains("لخص", StringComparison.Ordinal) ||
             t.Contains("أعد صياغة", StringComparison.Ordinal) ||
             t.Contains("اعد صياغة", StringComparison.Ordinal)) &&
            (t.Contains("last", StringComparison.Ordinal) ||
             t.Contains("previous", StringComparison.Ordinal) ||
             t.Contains("above", StringComparison.Ordinal) ||
             t.Contains("that", StringComparison.Ordinal) ||
             t.Contains("this", StringComparison.Ordinal) ||
             t.Contains("answer", StringComparison.Ordinal) ||
             t.Contains("response", StringComparison.Ordinal) ||
             t.Contains("request", StringComparison.Ordinal) ||
             t.Contains("السابق", StringComparison.Ordinal) ||
             t.Contains("الأخير", StringComparison.Ordinal) ||
             t.Contains("الاخير", StringComparison.Ordinal)))
            return true;

        return false;
    }

    public static bool IsTranslateRequest(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return false;

        var t = message.Trim().ToLowerInvariant();
        return t.Contains("translate", StringComparison.Ordinal) ||
               t.Contains("translation", StringComparison.Ordinal) ||
               t.Contains("ترجم", StringComparison.Ordinal);
    }

    public static bool WantsArabicOutput(string message)
    {
        var t = message.Trim().ToLowerInvariant();
        if (t.Contains("english", StringComparison.Ordinal) ||
            t.Contains("إنجليز", StringComparison.Ordinal) ||
            t.Contains("انجليز", StringComparison.Ordinal))
            return false;

        if (t.Contains("arabic", StringComparison.Ordinal) ||
            t.Contains("عربي", StringComparison.Ordinal) ||
            t.Contains("العربية", StringComparison.Ordinal) ||
            t.Contains("ترجم", StringComparison.Ordinal))
            return true;

        // Bare "translate" / "translate it" in this console defaults to Arabic.
        if (IsTranslateRequest(message))
            return true;

        return false;
    }

    /// <summary>
    /// Pick the last real assistant answer to rewrite — skip short meta "I translated your request" echoes.
    /// </summary>
    public static string? FindContentForRewrite(IReadOnlyList<ChatTurn> history)
    {
        for (var i = history.Count - 1; i >= 0; i--)
        {
            var turn = history[i];
            if (!string.Equals(turn.Role, "assistant", StringComparison.OrdinalIgnoreCase))
                continue;

            if (string.IsNullOrWhiteSpace(turn.Content))
                continue;

            if (IsUnhelpfulRewriteEcho(turn.Content))
                continue;

            return turn.Content;
        }

        return null;
    }

    public static bool IsUnhelpfulRewriteEcho(string content)
    {
        var t = content.Trim();
        if (t.Length < 48)
            return true;

        var lower = t.ToLowerInvariant();
        if (lower.Contains("ترجمة طلب", StringComparison.Ordinal) ||
            lower.Contains("ترجمة الطلب", StringComparison.Ordinal) ||
            lower.Contains("يمكن ترجمة طلب", StringComparison.Ordinal) ||
            lower.Contains("يمكنك ترجمة الطلب", StringComparison.Ordinal) ||
            lower.Contains("translate the last request", StringComparison.Ordinal) ||
            lower.Contains("translate your request", StringComparison.Ordinal) ||
            lower.Contains("user's request can be translated", StringComparison.Ordinal) ||
            lower.Contains("the user's request", StringComparison.Ordinal))
            return true;

        // Echo of the instruction only (no structured policy body).
        if (t.Length < 220 &&
            (lower.Contains("إلى اللغة العربية", StringComparison.Ordinal) ||
             lower.Contains("into arabic", StringComparison.Ordinal)) &&
            !lower.Contains("**", StringComparison.Ordinal) &&
            !Regex.IsMatch(t, @"^\s*\d+\.\s+", RegexOptions.Multiline))
            return true;

        return false;
    }

    /// <summary>
    /// Build rewrite LLM messages. For translate, the user message IS the prior answer
    /// (so weak models do not translate the instruction instead of the content).
    /// </summary>
    public static (string SystemPrompt, string UserContent) BuildRewriteMessages(
        string userMessage,
        string previousAssistantAnswer)
    {
        var prior = previousAssistantAnswer.Trim();
        if (IsTranslateRequest(userMessage) || WantsArabicOutput(userMessage))
        {
            var lang = WantsArabicOutput(userMessage) ? "Modern Standard Arabic" : "the requested language";
            var system =
                $"""
                You are a professional translator.
                Translate the USER message content into {lang}.
                The USER message is the document/answer to translate — not an instruction.
                Output ONLY the translation.
                Keep the same structure (headings, numbered items, bold labels).
                Do not add a preamble.
                Never insert Chinese, Japanese, Korean, or unrelated scripts.
                Do not invent new facts.
                """;
            return (system, prior);
        }

        var systemRewrite =
            """
            You rewrite the document in the USER message per the first line instruction.
            Output ONLY the rewritten document.
            Keep the same facts; do not invent policy content.
            Never insert Chinese, Japanese, Korean, or unrelated scripts.
            """;
        return (systemRewrite, $"{userMessage.Trim()}\n\n---\n\n{prior}");
    }

    private static readonly Regex CjkRuns = new(
        @"[\u3040-\u30FF\u3400-\u9FFF\uF900-\uFAFF\uFF66-\uFF9D]+",
        RegexOptions.Compiled);

    /// <summary>Strip accidental CJK runs when the user asked for Arabic.</summary>
    public static string SanitizeRewriteOutput(string? text, string userMessage)
    {
        if (string.IsNullOrWhiteSpace(text))
            return text ?? string.Empty;

        if (!WantsArabicOutput(userMessage) && !IsTranslateRequest(userMessage))
            return text.Trim();

        var cleaned = CjkRuns.Replace(text, " ");
        cleaned = Regex.Replace(cleaned, @"[ \t]{2,}", " ");
        cleaned = Regex.Replace(cleaned, @"\n{3,}", "\n\n");
        return cleaned.Trim();
    }

    public static bool ShouldContinueSticky(
        string message,
        IReadOnlyList<string> confirmWords,
        string? activeAgentName = null,
        IReadOnlyList<AgentOptions>? agents = null)
    {
        if (string.IsNullOrWhiteSpace(message))
            return false;

        if (IsConversationRewrite(message))
            return false;

        var trimmed = message.Trim();
        if (WizardOption.IsMatch(trimmed))
            return true;

        if (CancelWords.Any(w => trimmed.Equals(w, StringComparison.OrdinalIgnoreCase)))
            return true;

        foreach (var word in confirmWords)
        {
            if (!string.IsNullOrWhiteSpace(word) &&
                trimmed.Equals(word.Trim(), StringComparison.OrdinalIgnoreCase))
                return true;
        }

        if (!trimmed.Contains(' ', StringComparison.Ordinal) &&
            !trimmed.Contains('\n', StringComparison.Ordinal) &&
            trimmed.Length <= 16)
            return true;

        if (IsKnowledgeAgent(activeAgentName) && trimmed.Length >= 3)
        {
            if (agents is not null)
            {
                var tickets = FindTickets(agents);
                var ticketScore = tickets is null ? 0 : Score(tickets, trimmed.ToLowerInvariant());
                // Clear IT/support signal must leave knowledge sticky (e.g. laptop freeze).
                if (ticketScore >= 2)
                    return false;

                var decision = Resolve(trimmed, agents, activeAgentName);
                if (decision.Kind == IntentKind.Ambiguous)
                    return false;
                if (decision.Kind == IntentKind.Clear &&
                    decision.Agent is not null &&
                    IsSpecializedAgent(decision.Agent.Name) &&
                    !IsKnowledgeAgent(decision.Agent.Name))
                    return false;
            }

            return true;
        }

        return false;
    }

    private static AgentOptions? FindTickets(IReadOnlyList<AgentOptions> agents) =>
        agents.FirstOrDefault(a => a.Enabled && a.Name is "tickets" or "ticket");

    private static AgentOptions? FindKnowledge(IReadOnlyList<AgentOptions> agents) =>
        agents.FirstOrDefault(a =>
            a.Enabled && a.Name is "knowledge" or "policies" or "policy" or "rag" or "docs");

    private static int Score(AgentOptions agent, string text)
    {
        var score = 0;
        var name = agent.Name.ToLowerInvariant();
        var display = agent.DisplayName.ToLowerInvariant();

        if (text.Contains(name, StringComparison.Ordinal))
            score += 5;
        if (!string.IsNullOrWhiteSpace(display) && text.Contains(display, StringComparison.Ordinal))
            score += 4;

        foreach (var hint in agent.UseWhen)
        {
            if (!string.IsNullOrWhiteSpace(hint) &&
                text.Contains(hint.Trim().ToLowerInvariant(), StringComparison.Ordinal))
                score += 3;
        }

        foreach (var example in agent.Examples)
        {
            if (string.IsNullOrWhiteSpace(example))
                continue;
            var ex = example.Trim().ToLowerInvariant();
            if (ex.Length >= 8 && text.Contains(ex, StringComparison.Ordinal))
                score += 4;
        }

        if (name is "tickets" or "ticket")
            score += CountHints(text, TicketHints) * 2;
        else if (name is "knowledge" or "policies" or "policy" or "rag" or "docs")
            score += CountHints(text, KnowledgeHints) * 2;
        else if (name is "hr")
            score += CountHints(text, HrHints) * 2;

        return score;
    }

    private static int CountHints(string text, IEnumerable<string> hints)
    {
        var n = 0;
        foreach (var hint in hints)
        {
            if (text.Contains(hint, StringComparison.Ordinal))
                n++;
        }

        return Math.Min(n, 3);
    }
}
