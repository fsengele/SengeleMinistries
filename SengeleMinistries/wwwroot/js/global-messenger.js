/* =========================================================
   SENGELE MESSENGER GLOBAL — PRAYER & HOPE
   Floating private conversations
   ========================================================= */
(() => {
    "use strict";

    const root = document.getElementById("smGlobalMessenger");

    // Keep the existing full Messenger page in charge of its own
    // connection until its integration is completed.
    if (!root || document.getElementById("smMessenger")) return;

    const memberId = Number(root.dataset.memberId);
    const token = root.querySelector(
        'input[name="__RequestVerificationToken"]'
    )?.value;

    if (!Number.isSafeInteger(memberId) || memberId <= 0 || !token) return;

    const T = (en, fr) => root.dataset.language === "fr" ? fr : en;
    const panel = document.getElementById("smGlobalMessengerPanel");
    const launcher = document.getElementById("smGlobalMessengerToggle");
    const panelClose = document.getElementById("smGlobalPanelClose");
    const search = document.getElementById("smGlobalConversationSearch");
    const list = document.getElementById("smGlobalConversationList");
    const badge = document.getElementById("smGlobalUnreadBadge");
    const status = document.getElementById("smGlobalConnectionStatus");
    const dock = document.getElementById("smGlobalChatWindows");

    if ([panel, launcher, panelClose, search, list, badge, status, dock]
        .some(element => !element)) return;

    const chats = new Map();
    const inbox = new Map();
    const online = new Set();
    const incomingIds = new Set();
    const storageKey = "sengele-messenger-windows-v1:" + memberId;
    const themeKey = "sengele-ai-theme";
    const mobile = window.matchMedia("(max-width: 760px)");
    const maxWindows = 4;
    let connection = null;
    let reconnectTimer = null;
    let starting = false;
    let refreshing = false;
    let refreshAgain = false;
    let incomingSignal = false;
    let initialized = false;
    let presenceKnown = false;
    let presenceVersion = 0;
    let stopped = false;

    // =====================================================
    // SAFE DOM, THEME AND API
    // =====================================================

    function el(tag, className, text) {
        const node = document.createElement(tag);
        if (className) node.className = className;
        if (text !== undefined) node.textContent = String(text);
        return node;
    }

    function button(className, text, label) {
        const node = el("button", className, text);
        node.type = "button";
        if (label) {
            node.title = label;
            node.setAttribute("aria-label", label);
        }
        return node;
    }

    function positiveId(value) {
        const id = Number(value);
        return Number.isSafeInteger(id) && id > 0 ? id : 0;
    }

    function applyTheme() {
        let theme = "dark";
        try {
            theme = localStorage.getItem(themeKey) === "light"
                ? "light" : "dark";
        } catch { /* Storage is optional. */ }
        root.dataset.theme = theme;
    }

    function urlFor(base, parameters = {}) {
        if (!base) throw new Error(root.dataset.errorLabel);
        const url = new URL(base, window.location.origin);
        if (url.origin !== window.location.origin) {
            throw new Error(root.dataset.errorLabel);
        }
        for (const [key, value] of Object.entries(parameters)) {
            if (value !== undefined && value !== null) {
                url.searchParams.set(key, String(value));
            }
        }
        return url.href;
    }

    async function requestJson(base, options = {}, parameters = {}) {
        const response = await fetch(urlFor(base, parameters), {
            ...options,
            credentials: "same-origin",
            cache: "no-store",
            headers: {
                Accept: "application/json",
                ...(options.headers || {})
            }
        });

        if (response.redirected || response.status === 401) {
            const error = new Error(T("Please sign in again.",
                "Veuillez vous reconnecter."));
            error.status = 401;
            throw error;
        }

        const type = response.headers.get("content-type") || "";
        const data = type.includes("application/json")
            ? await response.json() : null;

        if (!response.ok || !data || data.success === false) {
            const error = new Error(typeof data?.message === "string"
                ? data.message : root.dataset.errorLabel);
            error.status = response.status;
            throw error;
        }

        return data;
    }

    function postForm(base, fields) {
        const body = new FormData();
        body.append("__RequestVerificationToken", token);
        for (const [key, value] of Object.entries(fields)) {
            body.append(key, String(value));
        }
        return requestJson(base, {
            method: "POST",
            headers: { RequestVerificationToken: token },
            body
        });
    }

    function avatar(conversation) {
        const node = el("div", "sm-global-avatar");
        const initial = Array.from(
            String(conversation.displayName || "?").trim()
        )[0]?.toUpperCase() || "?";

        node.textContent = initial;
        node.setAttribute("aria-hidden", "true");

        if (conversation.profileImageUrl) {
            try {
                const url = new URL(conversation.profileImageUrl,
                    window.location.origin);
                // Do not request third-party tracking images.
                if (url.origin === window.location.origin &&
                    !url.username && !url.password &&
                    ["https:", "http:"].includes(url.protocol)) {
                    const image = el("img");
                    image.alt = "";
                    image.referrerPolicy = "no-referrer";
                    image.src = url.href;
                    image.addEventListener("error", () => image.remove(),
                        { once: true });
                    node.prepend(image);
                    // Keep the fallback initial behind the image.
                    image.style.position = "absolute";
                    image.style.inset = "0";
                }
            } catch { /* Use the initial instead. */ }
        }

        const dot = el("span", "sm-global-presence-dot");
        dot.classList.toggle("online",
            presenceKnown && online.has(conversation.otherMemberId));
        node.append(dot);
        return node;
    }

    function timeLabel(value) {
        if (!value) return "";
        let text = String(value);
        if (!/(Z|[+-]\d{2}:\d{2})$/i.test(text)) text += "Z";
        const date = new Date(text);
        if (Number.isNaN(date.getTime())) return "";
        const sameDay = date.toDateString() === new Date().toDateString();
        return new Intl.DateTimeFormat(
            root.dataset.language === "fr" ? "fr-FR" : "en-US",
            sameDay ? { hour: "numeric", minute: "2-digit" }
                : {
                    month: "short", day: "numeric", year: "numeric",
                    hour: "numeric", minute: "2-digit"
                }
        ).format(date);
    }

    // =====================================================
    // SESSION WINDOW STATE — no message content or drafts
    // =====================================================

    function saveWindows() {
        if (stopped) return;
        try {
            sessionStorage.setItem(storageKey, JSON.stringify(
                Array.from(chats.values(), chat => ({
                    id: chat.id,
                    minimized: chat.minimized,
                    maximized: chat.maximized
                }))
            ));
        } catch { /* Storage is optional. */ }
    }

    function restoreWindows() {
        try {
            const rows = JSON.parse(sessionStorage.getItem(storageKey) || "[]");
            if (!Array.isArray(rows)) return;
            for (const row of rows.slice(-maxWindows)) {
                const id = positiveId(row?.id);
                if (id && inbox.has(id)) {
                    openChat(id, {
                        minimized: row.minimized === true,
                        maximized: row.maximized === true
                    });
                }
            }
        } catch { /* Ignore invalid saved state. */ }
    }

    function setPanel(open) {
        panel.hidden = !open;
        launcher.setAttribute("aria-expanded", String(open));
        layoutWindows();
        if (open) {
            search.focus({ preventScroll: true });
            refresh();
        }
    }

    function layoutWindows() {
        const items = Array.from(chats.values());
        const expanded = items.filter(chat => !chat.minimized);
        // The most recently opened/selected window takes priority.
        const lastExpanded = expanded[expanded.length - 1];
        const maximized = expanded.filter(chat => chat.maximized).pop();
        let remaining = Math.max(0, window.innerWidth -
            (mobile.matches ? 28 : 125));
        const visible = new Set();

        if (panel.hidden) {
            if (mobile.matches) {
                const last = lastExpanded || items[items.length - 1];
                if (last) visible.add(last.id);
            } else if (maximized) {
                visible.add(maximized.id);
            } else {
                for (const chat of [...items].reverse()) {
                    const tablet = window.innerWidth <= 992;
                    const width = chat.minimized
                        ? (tablet ? 180 : 220)
                        : (tablet ? 290 : 330);
                    const cost = width + (visible.size ? 12 : 0);
                    if (cost <= remaining || visible.size === 0) {
                        visible.add(chat.id);
                        remaining -= cost;
                    }
                }
            }
        }

        for (const chat of items) {
            chat.window.hidden = !visible.has(chat.id);
            chat.window.classList.toggle("minimized", chat.minimized);
            chat.window.classList.toggle("maximized",
                chat.maximized && !chat.minimized);
            chat.minimize.textContent = chat.minimized ? "□" : "−";
            const label = chat.minimized ? T("Restore", "Restaurer")
                : root.dataset.minimizeLabel;
            chat.minimize.title = label;
            chat.minimize.setAttribute("aria-label", label);
        }
    }

    // =====================================================
    // INBOX, COUNTERS AND PRESENCE
    // =====================================================

    function setBadge(count) {
        badge.textContent = count > 99 ? "99+" : String(count);
        badge.hidden = count <= 0;
        launcher.setAttribute("aria-label", count > 0
            ? T("Messenger: ", "Messenger : ") + count +
            T(" unread messages", " messages non lus")
            : T("Open Messenger", "Ouvrir Messenger"));
    }

    function renderInbox() {
        const query = search.value.trim().toLocaleLowerCase();
        list.replaceChildren();
        const rows = [...inbox.values()].filter(c =>
            String(c.displayName || "").toLocaleLowerCase().includes(query));

        for (const conversation of rows) {
            const item = button("sm-global-conversation-item");
            item.classList.toggle("active", chats.has(conversation.id));
            const text = el("div", "sm-global-conversation-text");
            text.append(
                el("span", "sm-global-conversation-name",
                    conversation.displayName || "?"),
                el("span", "sm-global-conversation-preview",
                    conversation.lastMessage ||
                    T("New conversation", "Nouvelle conversation"))
            );
            item.append(avatar(conversation), text);
            if (conversation.unreadCount > 0) {
                item.append(el("span", "sm-global-conversation-unread",
                    conversation.unreadCount));
            }
            item.addEventListener("click", () => {
                setPanel(false);
                openChat(conversation.id, { activate: true });
            });
            list.append(item);
        }

        if (!rows.length) list.append(el("div", "sm-global-empty",
            query ? T("No matching conversations.",
                "Aucune conversation correspondante.") : root.dataset.emptyLabel));
    }

    function updateHeaders() {
        for (const chat of chats.values()) {
            const c = inbox.get(chat.id);
            if (!c) continue;
            chat.name.textContent = c.displayName || "?";
            chat.avatar.replaceWith(avatar(c));
            chat.avatar = chat.header.firstElementChild;
            const isOnline = presenceKnown && online.has(c.otherMemberId);
            chat.presence.textContent = !presenceKnown
                ? T("Presence unavailable", "Présence indisponible")
                : isOnline ? root.dataset.onlineLabel : root.dataset.offlineLabel;
            chat.presence.classList.toggle("online", isOnline);
            chat.window.classList.toggle("has-unread", c.unreadCount > 0);
        }
    }

    function invalidateSession() {
        if (stopped) return;
        stopped = true;
        clearTimeout(reconnectTimer);
        for (const chat of [...chats.values()]) closeChat(chat.id);
        inbox.clear();
        incomingIds.clear();
        online.clear();
        list.replaceChildren();
        try { sessionStorage.removeItem(storageKey); } catch { }
        root.hidden = true;
        if (connection) connection.stop().catch(() => { });
    }

    async function refresh() {
        if (stopped) return;
        if (refreshing) {
            refreshAgain = true;
            return;
        }

        refreshing = true;

        try {
            const ids = [...incomingIds];
            const hadIncoming = incomingSignal;
            incomingIds.clear();
            incomingSignal = false;
            const data = await requestJson(root.dataset.inboxUrl);
            if (stopped) return;

            const previous = new Map(inbox);
            inbox.clear();
            for (const row of Array.isArray(data.conversations)
                ? data.conversations : []) {
                const id = positiveId(row.id);
                const otherMemberId = positiveId(row.otherMemberId);
                if (id && otherMemberId && otherMemberId !== memberId) {
                    inbox.set(id, {
                        ...row, id, otherMemberId,
                        unreadCount: Math.max(0, Number(row.unreadCount) || 0)
                    });
                }
            }

            for (const id of [...chats.keys()]) {
                if (!inbox.has(id)) closeChat(id);
            }

            const first = !initialized;
            initialized = true;
            if (first) restoreWindows();

            // Server data, not the SignalR payload, controls access.
            // Inbox comparison also recovers notifications missed while
            // reconnecting. Initial historical unread messages stay in the inbox.
            const newUnread = [...inbox.values()].filter(c =>
                c.unreadCount > (previous.get(c.id)?.unreadCount || 0) &&
                (!first || hadIncoming));

            const autoOpen = new Set(ids.filter(id =>
                (inbox.get(id)?.unreadCount || 0) > 0));
            for (const c of newUnread) autoOpen.add(c.id);

            // Oldest first, so the latest conversation has highest priority.
            for (const id of [...autoOpen].slice(0, maxWindows).reverse()) {
                openChat(id, { incoming: true });
            }

            renderInbox();
            updateHeaders();

            const fallbackCount = [...inbox.values()].reduce(
                (sum, c) => sum + c.unreadCount, 0);
            setBadge(fallbackCount);

            // Total may include conversations outside the 100-row inbox.
            try {
                const total = await requestJson(root.dataset.unreadUrl);
                if (stopped) return;
                const count = total.unreadCount ?? total.count;
                if (Number.isSafeInteger(count) && count >= 0) setBadge(count);
            } catch (error) {
                if (error.status === 401) {
                    invalidateSession();
                    return;
                }
            }

            await Promise.all([...chats.values()].filter(chat =>
                !chat.minimized && !chat.window.hidden
            ).map(chat => loadMessages(chat)));

        } catch (error) {
            if (error.status === 401 || error.status === 403) {
                invalidateSession();
            } else if (!stopped) {
                status.textContent = error.message;
            }
        } finally {
            refreshing = false;
            if (refreshAgain && !stopped) {
                refreshAgain = false;
                refresh();
            }
        }
    }

    // =====================================================
    // WINDOW CREATION AND CONTROLS
    // =====================================================

    function promote(chat) {
        chats.delete(chat.id);
        chats.set(chat.id, chat);
        dock.append(chat.window);
    }

    function openChat(id, options = {}) {
        if (stopped) return;
        const c = inbox.get(id);
        if (!c) return;
        let chat = chats.get(id);

        if (chat) {
            // An incoming message must not steal focus or clear a draft.
            if (options.activate) {
                chat.minimized = false;
                for (const other of chats.values()) {
                    if (other !== chat) other.maximized = false;
                }
                promote(chat);
            }
        } else {
            if (chats.size >= maxWindows) {
                // Keep drafts and in-flight sends; remaining conversations
                // can always be accessed through the conversation panel.
                const candidate = [...chats.values()].find(item =>
                    !item.sending && !item.input.value.trim());
                if (!candidate) return;
                closeChat(candidate.id);
            }

            chat = createChat(c);
            chat.minimized = options.minimized === true;
            chat.maximized = options.maximized === true;

            // Keep a single maximized window; a new popup should be reachable.
            for (const other of chats.values()) other.maximized = false;
            chats.set(id, chat);
            dock.append(chat.window);
        }

        if (options.incoming) chat.window.classList.add("has-unread");
        updateHeaders();
        layoutWindows();
        saveWindows();
        renderInbox();

        if (!chat.minimized && !chat.window.hidden) {
            loadMessages(chat, !chat.loaded);
        }

        if (options.activate && !chat.window.hidden) {
            chat.input.focus({ preventScroll: true });
        }
    }

    function createChat(c) {
        const windowNode = el("section", "sm-global-chat-window");
        windowNode.setAttribute("aria-label", T("Conversation with ",
            "Conversation avec ") + c.displayName);

        const header = el("header", "sm-global-chat-header");
        const avatarNode = avatar(c);
        const info = el("div", "sm-global-chat-header-info");
        const name = el("strong", "sm-global-chat-name", c.displayName || "?");
        const presence = el("span", "sm-global-chat-status");
        info.append(name, presence);

        const actions = el("div", "sm-global-chat-actions");
        const minimize = button("sm-global-icon-button", "−",
            root.dataset.minimizeLabel);
        const maximize = button("sm-global-icon-button", "□",
            root.dataset.maximizeLabel);
        const close = button("sm-global-icon-button", "×", root.dataset.closeLabel);
        actions.append(minimize, maximize, close);
        header.append(avatarNode, info, actions);

        const body = el("div", "sm-global-chat-body");
        const history = el("div", "sm-global-chat-messages");
        const older = button("sm-global-load-older",
            T("Load older messages", "Charger les anciens messages"));
        older.hidden = true;
        const messageList = el("div");
        messageList.append(el("div", "sm-global-empty", root.dataset.loadingLabel));
        history.append(older, messageList);

        const typing = el("div", "sm-global-typing");
        typing.hidden = true;
        typing.setAttribute("role", "status");
        const typingText = el("span", "", root.dataset.typingLabel);
        const dots = el("span", "sm-global-typing-dots");
        dots.setAttribute("aria-hidden", "true");
        for (let index = 0; index < 3; index++) dots.append(el("span"));
        typing.append(typingText, dots);

        const form = el("form", "sm-global-chat-composer");
        const row = el("div", "sm-global-compose-row");
        const input = el("textarea", "sm-global-chat-input");
        input.rows = 1;
        input.maxLength = 4000;
        input.placeholder = root.dataset.placeholder;
        input.setAttribute("aria-label", root.dataset.placeholder);
        const send = el("button", "sm-global-chat-send", "➤");
        send.type = "submit";
        send.title = root.dataset.sendLabel;
        send.setAttribute("aria-label", root.dataset.sendLabel);
        send.disabled = true;
        row.append(input, send);
        const feedback = el("div", "sm-global-chat-feedback");
        feedback.setAttribute("role", "status");
        form.append(row, feedback);
        body.append(history, typing, form);
        windowNode.append(header, body);

        const chat = {
            id: c.id, otherId: c.otherMemberId, window: windowNode,
            header, avatar: avatarNode, name, presence, minimize, maximize,
            history, older, messageList, typing, input, send, feedback,
            messages: new Map(), loaded: false, loading: false,
            hasOlder: false, sending: false, minimized: false,
            maximized: false, interacted: false, readInFlight: false,
            lastRead: 0, lastTyping: 0, typingTimer: null, receivedTypingTimer: null
        };

        minimize.addEventListener("click", () => {
            chat.minimized = !chat.minimized;
            chat.maximized = false;
            if (!chat.minimized) promote(chat);
            else stopTyping(chat);
            layoutWindows();
            saveWindows();
            if (!chat.minimized) loadMessages(chat, !chat.loaded);
        });

        maximize.addEventListener("click", () => {
            const wasMaximized = chat.maximized;
            for (const other of chats.values()) other.maximized = false;
            chat.maximized = !wasMaximized;
            chat.minimized = false;
            promote(chat);
            layoutWindows();
            saveWindows();
            loadMessages(chat, !chat.loaded);
        });

        close.addEventListener("click", () => {
            if (chat.sending) return;
            if (chat.input.value.trim() &&
                !window.confirm(T("Discard this unsent message?",
                    "Abandonner ce message non envoyé ?"))) return;
            closeChat(chat.id);
        });

        older.addEventListener("click", () => loadMessages(chat, false, true));

        // Read receipts require actual interaction with the chat, not simply
        // an automatically opened notification.
        windowNode.addEventListener("focusin", () => {
            chat.interacted = true;
            markRead(chat);
        });
        windowNode.addEventListener("pointerdown", () => {
            chat.interacted = true;
            markRead(chat);
        });
        history.addEventListener("scroll", () => markRead(chat));
        input.addEventListener("input", () => {
            updateComposer(chat);
            notifyTyping(chat);
        });
        input.addEventListener("blur", () => stopTyping(chat));
        input.addEventListener("keydown", event => {
            if (event.key === "Enter" && !event.shiftKey &&
                !event.isComposing && !mobile.matches && !send.disabled) {
                event.preventDefault();
                form.requestSubmit();
            }
        });
        form.addEventListener("submit", event => {
            event.preventDefault();
            sendMessage(chat);
        });

        return chat;
    }

    function closeChat(id) {
        const chat = chats.get(id);
        if (!chat) return;
        stopTyping(chat);
        clearTimeout(chat.receivedTypingTimer);
        chat.messages.clear();
        chat.input.value = "";
        chat.window.remove();
        chats.delete(id);
        layoutWindows();
        saveWindows();
        if (!stopped) renderInbox();
    }

    function currentChat(chat) {
        return !stopped && chats.get(chat.id) === chat;
    }

    function updateComposer(chat) {
        chat.send.disabled = chat.sending || !chat.input.value.trim();
    }

    function feedback(chat, message = "", error = false) {
        chat.feedback.textContent = message;
        chat.feedback.classList.toggle("error", error);
    }

    function nearBottom(chat) {
        return chat.history.scrollHeight - chat.history.scrollTop -
            chat.history.clientHeight < 90;
    }

    // =====================================================
    // AUTHORIZED MESSAGE HISTORY AND READ RECEIPTS
    // =====================================================

    function renderMessages(chat, scrollBottom = false) {
        chat.messageList.replaceChildren();
        const ordered = [...chat.messages.values()].sort((a, b) => a.id - b.id);

        if (!ordered.length) chat.messageList.append(el("div", "sm-global-empty",
            T("Start your conversation.", "Commencez votre conversation.")));

        for (const message of ordered) {
            const mine = Number(message.senderMemberId) === memberId;
            const row = el("div", "sm-global-message-row" + (mine ? " mine" : ""));
            const bubble = el("div", "sm-global-message-bubble");
            let meta = timeLabel(message.createdAtUtc);
            if (mine) meta += message.readAtUtc
                ? " · " + root.dataset.readLabel + " ✓✓"
                : " · " + root.dataset.sentLabel + " ✓";
            // textContent is used by el(): member content is never HTML.
            bubble.append(el("div", "sm-global-message-content", message.content),
                el("div", "sm-global-message-meta", meta));
            row.append(bubble);
            chat.messageList.append(row);
        }

        chat.older.hidden = !chat.hasOlder;
        if (scrollBottom) chat.history.scrollTop = chat.history.scrollHeight;
        requestAnimationFrame(() => markRead(chat));
    }

    async function loadMessages(chat, forceBottom = false, older = false) {
        if (!currentChat(chat) || chat.loading ||
            (older && (!chat.hasOlder || !chat.messages.size))) return;

        chat.loading = true;
        chat.older.disabled = true;
        const params = { conversationId: chat.id };
        if (older) params.beforeMessageId = Math.min(...chat.messages.keys());

        try {
            const data = await requestJson(root.dataset.messagesUrl, {}, params);
            if (!currentChat(chat)) return;
            const rows = Array.isArray(data.messages) ? data.messages : [];
            const oldHeight = chat.history.scrollHeight;
            const oldTop = chat.history.scrollTop;
            const shouldScroll = !older && (forceBottom || nearBottom(chat));

            // A long interruption can create a gap; restart from the latest
            // server page and allow the member to load older messages.
            if (!older && rows.length === 50 && chat.messages.size &&
                !rows.some(m => chat.messages.has(Number(m.id)))) {
                chat.messages.clear();
                chat.hasOlder = true;
            }

            if (!chat.loaded || older) chat.hasOlder = rows.length === 50;

            for (const message of rows) {
                const id = positiveId(message.id);
                if (id) chat.messages.set(id, { ...message, id });
            }

            chat.loaded = true;
            renderMessages(chat, shouldScroll);

            if (older) chat.history.scrollTop = oldTop +
                chat.history.scrollHeight - oldHeight;
            else if (!shouldScroll) chat.history.scrollTop = oldTop;

        } catch (error) {
            if (!currentChat(chat)) return;
            if (error.status === 401) invalidateSession();
            else if ([403, 404].includes(error.status)) closeChat(chat.id);
            else feedback(chat, error.message, true);
        } finally {
            chat.loading = false;
            chat.older.disabled = false;
        }
    }

    async function markRead(chat) {
        if (!currentChat(chat) || !chat.interacted || chat.readInFlight ||
            chat.minimized || chat.window.hidden || !panel.hidden ||
            document.visibilityState !== "visible" || !document.hasFocus() ||
            !nearBottom(chat)) return;

        const unread = [...chat.messages.values()].filter(m =>
            Number(m.senderMemberId) !== memberId && !m.readAtUtc);
        if (!unread.length) return;
        const throughMessageId = Math.max(...unread.map(m => m.id));
        if (throughMessageId <= chat.lastRead) return;

        chat.readInFlight = true;
        try {
            await postForm(root.dataset.readUrl, {
                conversationId: chat.id, throughMessageId
            });
            if (!currentChat(chat)) return;
            chat.lastRead = throughMessageId;
            for (const message of unread) {
                if (message.id <= throughMessageId) {
                    message.readAtUtc = new Date().toISOString();
                }
            }
            refresh();
        } catch (error) {
            if (error.status === 401) invalidateSession();
            else if ([403, 404].includes(error.status)) closeChat(chat.id);
        } finally {
            chat.readInFlight = false;
        }
    }

    async function sendMessage(chat) {
        if (!currentChat(chat) || chat.sending) return;
        const content = chat.input.value.trim();
        if (!content || content.length > 4000) return;

        chat.sending = true;
        updateComposer(chat);
        stopTyping(chat);
        feedback(chat, T("Sending...", "Envoi en cours..."));

        try {
            const data = await postForm(root.dataset.sendUrl, {
                conversationId: chat.id, content
            });
            if (!currentChat(chat)) return;
            if (chat.input.value.trim() === content) chat.input.value = "";
            if (positiveId(data.message?.id)) {
                chat.messages.set(Number(data.message.id), data.message);
                renderMessages(chat, true);
            }
            feedback(chat);
            refresh();
        } catch (error) {
            if (!currentChat(chat)) return;
            if (error.status === 401) invalidateSession();
            else if ([403, 404].includes(error.status)) closeChat(chat.id);
            else feedback(chat, error.message, true);
        } finally {
            chat.sending = false;
            updateComposer(chat);
        }
    }

    // =====================================================
    // REAL-TIME PRESENCE, TYPING AND NOTIFICATIONS
    // =====================================================

    function connected() {
        return Boolean(connection && window.signalR &&
            connection.state === window.signalR.HubConnectionState.Connected);
    }

    function notifyTyping(chat) {
        if (!chat.input.value.trim()) {
            stopTyping(chat);
            return;
        }
        const now = Date.now();
        if (connected() && now - chat.lastTyping >= 1000) {
            chat.lastTyping = now;
            connection.invoke("SetTyping", chat.id, true).catch(() => { });
        }
        clearTimeout(chat.typingTimer);
        chat.typingTimer = setTimeout(() => stopTyping(chat), 2500);
    }

    function stopTyping(chat) {
        clearTimeout(chat.typingTimer);
        chat.typingTimer = null;
        if (chat.lastTyping && connected()) {
            connection.invoke("SetTyping", chat.id, false).catch(() => { });
        }
        chat.lastTyping = 0;
    }

    function handleTyping(data) {
        const chat = chats.get(positiveId(data?.conversationId));
        if (!chat || positiveId(data.memberId) !== chat.otherId) return;
        chat.typing.hidden = data.isTyping !== true;
        clearTimeout(chat.receivedTypingTimer);
        if (data.isTyping === true) {
            chat.receivedTypingTimer = setTimeout(() => {
                chat.typing.hidden = true;
            }, 4000);
        }
    }

    async function syncPresence() {
        if (!connected() || stopped) return;
        const version = ++presenceVersion;
        try {
            const ids = await connection.invoke("GetOnlineFriends");
            if (!connected() || stopped || version !== presenceVersion) return;
            online.clear();
            for (const value of Array.isArray(ids) ? ids : []) {
                const id = positiveId(value);
                if (id) online.add(id);
            }
            presenceKnown = true;
            renderInbox();
            updateHeaders();
        } catch {
            if (version === presenceVersion) {
                presenceKnown = false;
                updateHeaders();
                renderInbox();
            }
        }
    }

    function handlePresence(data) {
        const id = positiveId(data?.memberId);
        if (!id || id === memberId) return;
        if (data.isOnline === true) online.add(id);
        else online.delete(id);
        // If a snapshot was in flight, request a fresh one.
        syncPresence();
        updateHeaders();
        renderInbox();
    }

    function liveStatus(value) {
        status.textContent = value;
    }

    function disconnected() {
        presenceKnown = false;
        presenceVersion++;
        online.clear();
        for (const chat of chats.values()) chat.typing.hidden = true;
        updateHeaders();
        renderInbox();
    }

    function scheduleReconnect() {
        if (stopped || reconnectTimer) return;
        reconnectTimer = setTimeout(() => {
            reconnectTimer = null;
            startConnection();
        }, 10000);
    }

    async function startConnection() {
        if (stopped || starting) return;
        if (!window.signalR) {
            liveStatus(T("Live connection unavailable",
                "Connexion en direct indisponible"));
            return;
        }

        if (!connection) {
            connection = new window.signalR.HubConnectionBuilder()
                .withUrl(urlFor(root.dataset.hubUrl))
                .withAutomaticReconnect([0, 2000, 10000, 30000])
                .configureLogging(window.signalR.LogLevel.Warning)
                .build();

            connection.on("InboxChanged", () => refresh());
            connection.on("IncomingMessage", data => {
                // Only use identifiers; never trust event content as history.
                const id = positiveId(data?.conversationId ??
                    data?.message?.conversationId);
                if (id) incomingIds.add(id);
                incomingSignal = true;
                refresh();
            });
            connection.on("PresenceChanged", handlePresence);
            connection.on("TypingChanged", handleTyping);

            connection.onreconnecting(() => {
                disconnected();
                liveStatus(T("Reconnecting...", "Reconnexion..."));
            });
            connection.onreconnected(() => {
                liveStatus(T("Connected", "Connecté"));
                syncPresence();
                refresh();
            });
            connection.onclose(() => {
                disconnected();
                liveStatus(T("Live connection unavailable",
                    "Connexion en direct indisponible"));
                scheduleReconnect();
            });
        }

        if (connection.state !== window.signalR.HubConnectionState.Disconnected) {
            return;
        }

        starting = true;
        try {
            await connection.start();
            if (stopped) {
                await connection.stop();
                return;
            }
            liveStatus(T("Connected", "Connecté"));
            syncPresence();
            refresh();
        } catch {
            liveStatus(T("Live connection unavailable",
                "Connexion en direct indisponible"));
            scheduleReconnect();
        } finally {
            starting = false;
        }
    }

    // =====================================================
    // INITIALIZATION AND NAVIGATION
    // =====================================================

    launcher.addEventListener("click", () => setPanel(panel.hidden));
    panelClose.addEventListener("click", () => {
        setPanel(false);
        launcher.focus({ preventScroll: true });
    });
    search.addEventListener("input", renderInbox);
    window.addEventListener("resize", () => {
        layoutWindows();
        for (const chat of chats.values()) {
            if (!chat.window.hidden && !chat.minimized && !chat.loaded) {
                loadMessages(chat, true);
            }
        }
    });
    document.addEventListener("keydown", event => {
        if (event.key === "Escape" && !panel.hidden) {
            setPanel(false);
            launcher.focus({ preventScroll: true });
        }
    });
    document.addEventListener("visibilitychange", () => {
        if (document.visibilityState === "visible") {
            syncPresence();
            refresh();
        } else {
            for (const chat of chats.values()) stopTyping(chat);
        }
    });
    window.addEventListener("storage", event => {
        if (event.key === themeKey || event.key === null) applyTheme();
    });
    new MutationObserver(applyTheme).observe(document.documentElement, {
        attributes: true, attributeFilter: ["data-theme"]
    });

    // Revalidate the active session when the browser restores an old page.
    window.addEventListener("pageshow", event => {
        if (event.persisted) window.location.reload();
    });
    window.addEventListener("pagehide", () => {
        saveWindows();
        root.hidden = true;
    });

    // Refresh only while the tab is visible. SignalR remains the main channel.
    setInterval(() => {
        if (!stopped && document.visibilityState === "visible") {
            syncPresence();
            refresh();
        }
    }, 15000);

    applyTheme();
    root.hidden = false;
    refresh();
    startConnection();
})();
