(() => {
    "use strict";

    const root = document.getElementById("smMessenger");

    if (!root) return;

    // ==========================================
    // MESSENGER ELEMENTS
    // ==========================================

    const conversationList =
        document.getElementById("smConversationList");

    const conversationSearch =
        document.getElementById("smConversationSearch");

    const chatName =
        document.getElementById("smChatName");

    const chatAvatar =
        document.getElementById("smChatAvatar");

    const chatStatus =
        document.getElementById("smChatStatus");

    const chatMessages =
        document.getElementById("smChatMessages");

    const messageList =
        document.getElementById("smMessageList");

    const messageForm =
        document.getElementById("smMessageForm");

    const messageInput =
        document.getElementById("smMessageInput");

    const sendButton =
        document.getElementById("smSendMessage");

    const activeConversationInput =
        document.getElementById("smActiveConversationId");

    const feedback =
        document.getElementById("smChatFeedback");

    const loadOlderButton =
        document.getElementById("smLoadOlderMessages");

    const token = messageForm.querySelector(
        'input[name="__RequestVerificationToken"]'
    )?.value;

    const memberId = Number(root.dataset.memberId);

    const isFrench = root.dataset.language === "fr";

    const T = (en, fr) => isFrench ? fr : en;

    const welcomeContent = messageList.cloneNode(true);

    // ==========================================
    // MESSENGER STATE
    // ==========================================

    let conversations = [];

    let activeConversationId =
        Number(root.dataset.conversationId || 0);

    let messages = new Map();

    let drafts = new Map();

    let selectionVersion = 0;

    let messageRequestVersion = 0;

    let hasOlderMessages = false;

    let loadingOlder = false;

    let sending = false;

    let refreshing = false;

    let refreshAgain = false;

    let lastReadRequested = 0;

    let connection = null;

    let connectionStarting = false;

    let reconnectTimer = null;

    // ==========================================
    // SAFE DOM HELPERS
    // ==========================================

    function createElement(tag, className, text) {
        const element = document.createElement(tag);

        if (className) {
            element.className = className;
        }

        if (text !== undefined && text !== null) {
            element.textContent = String(text);
        }

        return element;
    }

    function setFeedback(text, error = false) {
        feedback.textContent = text || "";

        feedback.classList.toggle(
            "sm-chat-error",
            error
        );
    }

    function getInitial(name) {
        return Array.from(
            String(name || "?").trim()
        )[0]?.toUpperCase() || "?";
    }

    function safeImageUrl(value) {
        if (!value) return null;

        try {
            const url = new URL(
                value,
                window.location.origin
            );

            if (url.username || url.password) {
                return null;
            }

            if (
                url.origin === window.location.origin &&
                (url.protocol === "https:" ||
                    url.protocol === "http:")
            ) {
                return url.href;
            }

            if (url.protocol === "https:") {
                return url.href;
            }
        } catch {
            return null;
        }

        return null;
    }

    function fillAvatar(element, name, imageUrl) {
        element.replaceChildren();

        const safeUrl = safeImageUrl(imageUrl);

        if (safeUrl) {
            const image = document.createElement("img");

            image.src = safeUrl;

            image.alt = "";

            image.referrerPolicy = "no-referrer";

            image.style.width = "100%";

            image.style.height = "100%";

            image.style.objectFit = "cover";

            image.style.borderRadius = "50%";

            image.addEventListener("error", () => {
                element.textContent = getInitial(name);
            }, { once: true });

            element.appendChild(image);
        } else {
            element.textContent = getInitial(name);
        }
    }

    // ==========================================
    // DATE AND TIME
    // ==========================================

    function formatTime(value) {
        if (!value) return "";

        let text = String(value);

        // SQL Server datetime2 values represent UTC.

        if (!/(Z|[+-]\d{2}:\d{2})$/i.test(text)) {
            text += "Z";
        }

        const date = new Date(text);

        if (Number.isNaN(date.getTime())) {
            return "";
        }

        const today = new Date();

        const sameDay =
            date.toDateString() === today.toDateString();

        return new Intl.DateTimeFormat(
            isFrench ? "fr-FR" : "en-US",
            sameDay
                ? {
                    hour: "numeric",
                    minute: "2-digit"
                }
                : {
                    month: "short",
                    day: "numeric",
                    year: "numeric",
                    hour: "numeric",
                    minute: "2-digit"
                }
        ).format(date);
    }

    // ==========================================
    // SECURE API REQUESTS
    // ==========================================

    async function requestJson(url, options = {}) {
        const response = await fetch(url, {
            credentials: "same-origin",

            cache: "no-store",

            ...options,

            headers: {
                Accept: "application/json",
                ...(options.headers || {})
            }
        });

        if (response.redirected ||
            response.status === 401 ||
            response.status === 403) {

            throw new Error(T(
                "Your session may have expired. Please sign in again.",
                "Votre session a peut-être expiré. Veuillez vous reconnecter."
            ));
        }

        const contentType =
            response.headers.get("content-type") || "";

        if (!contentType.includes("application/json")) {
            throw new Error(root.dataset.errorLabel);
        }

        const data = await response.json();

        if (!response.ok || data.success === false) {
            const message =
                typeof data.message === "string"
                    ? data.message
                    : root.dataset.errorLabel;

            throw new Error(message);
        }

        return data;
    }

    function buildUrl(baseUrl, parameters = {}) {
        const url = new URL(
            baseUrl,
            window.location.origin
        );

        Object.entries(parameters).forEach(([key, value]) => {
            if (value !== null && value !== undefined) {
                url.searchParams.set(key, String(value));
            }
        });

        return url.toString();
    }

    async function postForm(url, fields) {
        if (!token) {
            throw new Error(T(
                "Security token unavailable.",
                "Jeton de sécurité indisponible."
            ));
        }

        const body = new FormData();

        body.append(
            "__RequestVerificationToken",
            token
        );

        Object.entries(fields).forEach(([key, value]) => {
            body.append(key, String(value));
        });

        return requestJson(url, {
            method: "POST",

            headers: {
                RequestVerificationToken: token
            },

            body
        });
    }

    // ==========================================
    // COMPOSER STATUS
    // ==========================================

    function updateComposer() {
        const available = conversations.some(
            c => c.id === activeConversationId
        );

        messageInput.disabled = !available;

        sendButton.disabled =
            !available ||
            sending ||
            !messageInput.value.trim();
    }

    // ==========================================
    // CONVERSATION LIST
    // ==========================================

    function renderConversations() {
        const search =
            conversationSearch.value.trim().toLowerCase();

        const filtered = conversations.filter(c =>
            String(c.displayName || "")
                .toLowerCase()
                .includes(search)
        );

        conversationList.replaceChildren();

        if (filtered.length === 0) {
            conversationList.appendChild(
                createElement(
                    "div",
                    "sm-chat-empty",
                    search
                        ? T(
                            "No matching conversations.",
                            "Aucune conversation correspondante."
                        )
                        : root.dataset.emptyConversationsLabel
                )
            );

            return;
        }

        const fragment = document.createDocumentFragment();

        for (const conversation of filtered) {
            const button = createElement(
                "button",
                "sm-conversation-item"
            );

            button.type = "button";

            button.classList.toggle(
                "active",
                conversation.id === activeConversationId
            );

            button.setAttribute(
                "aria-pressed",
                String(
                    conversation.id === activeConversationId
                )
            );

            const avatar = createElement(
                "div",
                "sm-chat-avatar"
            );

            fillAvatar(
                avatar,
                conversation.displayName,
                conversation.profileImageUrl
            );

            const text = createElement(
                "div",
                "sm-conversation-text"
            );

            text.appendChild(
                createElement(
                    "span",
                    "sm-conversation-name",
                    conversation.displayName
                )
            );

            text.appendChild(
                createElement(
                    "span",
                    "sm-conversation-preview",
                    conversation.lastMessage ||
                    T(
                        "New conversation",
                        "Nouvelle conversation"
                    )
                )
            );

            button.append(avatar, text);

            if (conversation.unreadCount > 0) {
                button.appendChild(
                    createElement(
                        "span",
                        "sm-conversation-unread",
                        conversation.unreadCount
                    )
                );
            }

            button.addEventListener("click", () => {
                selectConversation(conversation.id);
            });

            fragment.appendChild(button);
        }

        conversationList.appendChild(fragment);
    }

    // ==========================================
    // LOAD INBOX
    // ==========================================

    async function loadInbox() {
        const data = await requestJson(
            root.dataset.inboxUrl
        );

        conversations = Array.isArray(data.conversations)
            ? data.conversations
            : [];

        if (activeConversationId &&
            !conversations.some(
                c => c.id === activeConversationId
            )) {

            clearConversation();
        }

        renderConversations();

        updateComposer();
    }

    // ==========================================
    // CLEAR PRIVATE CONVERSATION
    // ==========================================

    function clearConversation() {
        if (activeConversationId) {
            drafts.set(
                activeConversationId,
                messageInput.value
            );
        }

        activeConversationId = 0;

        activeConversationInput.value = "0";

        selectionVersion++;

        messageRequestVersion++;

        messages.clear();

        lastReadRequested = 0;

        hasOlderMessages = false;

        loadingOlder = false;

        loadOlderButton.hidden = true;

        chatName.textContent = T(
            "Your conversations",
            "Vos conversations"
        );

        fillAvatar(chatAvatar, "SM", null);

        messageList.replaceChildren(
            ...Array.from(welcomeContent.childNodes)
                .map(node => node.cloneNode(true))
        );

        messageInput.value = "";

        updateComposer();
    }

    // ==========================================
    // OPEN CONVERSATION
    // ==========================================

    async function selectConversation(id) {
        const conversation = conversations.find(
            c => c.id === id
        );

        if (!conversation) return;

        if (activeConversationId) {
            drafts.set(
                activeConversationId,
                messageInput.value
            );
        }

        activeConversationId = id;

        activeConversationInput.value = String(id);

        selectionVersion++;

        messageRequestVersion++;

        messages.clear();

        lastReadRequested = 0;

        hasOlderMessages = false;

        loadingOlder = false;

        loadOlderButton.hidden = true;

        chatName.textContent =
            conversation.displayName;

        fillAvatar(
            chatAvatar,
            conversation.displayName,
            conversation.profileImageUrl
        );

        messageInput.value = drafts.get(id) || "";

        messageList.replaceChildren(
            createElement(
                "div",
                "sm-chat-empty",
                root.dataset.loadingLabel
            )
        );

        setFeedback("");

        renderConversations();

        updateComposer();

        const url = new URL(window.location.href);

        url.searchParams.set(
            "conversationId",
            String(id)
        );

        window.history.replaceState(
            null,
            "",
            url
        );

        try {
            await loadMessages(true);
        } catch (error) {
            setFeedback(error.message, true);
        }
    }

    // ==========================================
    // MESSAGE RENDERING
    // ==========================================

    function isNearBottom() {
        return (
            chatMessages.scrollHeight -
            chatMessages.scrollTop -
            chatMessages.clientHeight
        ) < 90;
    }

    function scrollToBottom() {
        chatMessages.scrollTop =
            chatMessages.scrollHeight;
    }

    function renderMessages(scrollBottom = false) {
        const ordered = Array.from(messages.values())
            .sort((a, b) => a.id - b.id);

        messageList.replaceChildren();

        if (ordered.length === 0) {
            messageList.appendChild(
                createElement(
                    "div",
                    "sm-chat-empty",
                    root.dataset.emptyMessagesLabel
                )
            );
        }

        for (const message of ordered) {
            const mine =
                Number(message.senderMemberId) === memberId;

            const row = createElement(
                "div",
                mine
                    ? "sm-message-row mine"
                    : "sm-message-row"
            );

            const bubble = createElement(
                "div",
                "sm-message-bubble"
            );

            // Never render member messages as raw HTML.

            const content = createElement(
                "div",
                "sm-message-content",
                message.content
            );

            let meta = formatTime(
                message.createdAtUtc
            );

            if (mine) {
                meta += message.readAtUtc
                    ? " · " + root.dataset.readLabel + " ✓✓"
                    : " · " + root.dataset.sentLabel + " ✓";
            }

            bubble.appendChild(content);

            bubble.appendChild(
                createElement(
                    "div",
                    "sm-message-meta",
                    meta
                )
            );

            row.appendChild(bubble);

            messageList.appendChild(row);
        }

        loadOlderButton.hidden =
            !hasOlderMessages;

        if (scrollBottom) {
            scrollToBottom();
        }

        requestAnimationFrame(() => {
            markVisibleMessagesAsRead();
        });
    }

    // ==========================================
    // LOAD NEWEST MESSAGES
    // ==========================================

    async function loadMessages(forceBottom = false) {
        if (!activeConversationId) return;

        const conversationId = activeConversationId;

        const selection = selectionVersion;

        const requestVersion =
            ++messageRequestVersion;

        const shouldScroll =
            forceBottom || isNearBottom();

        const data = await requestJson(
            buildUrl(
                root.dataset.messagesUrl,
                { conversationId }
            )
        );

        if (selection !== selectionVersion ||
            requestVersion !== messageRequestVersion ||
            conversationId !== activeConversationId) {

            return;
        }

        const incoming = Array.isArray(data.messages)
            ? data.messages
            : [];

        const wasEmpty = messages.size === 0;

        const overlap = incoming.some(
            message => messages.has(message.id)
        );

        // Avoid leaving gaps after a long disconnection.

        if (!wasEmpty && incoming.length === 50 && !overlap) {
            messages.clear();

            hasOlderMessages = true;
        }

        if (wasEmpty) {
            hasOlderMessages = incoming.length === 50;
        }

        incoming.forEach(message => {
            messages.set(message.id, message);
        });

        renderMessages(shouldScroll);
    }

    // ==========================================
    // LOAD OLDER MESSAGE HISTORY
    // ==========================================

    async function loadOlderMessages() {
        if (!activeConversationId ||
            loadingOlder ||
            !hasOlderMessages ||
            messages.size === 0) {

            return;
        }

        const conversationId = activeConversationId;

        const selection = selectionVersion;

        const oldestId = Math.min(
            ...messages.keys()
        );

        loadingOlder = true;

        loadOlderButton.disabled = true;

        try {
            const data = await requestJson(
                buildUrl(
                    root.dataset.messagesUrl,
                    {
                        conversationId,
                        beforeMessageId: oldestId
                    }
                )
            );

            if (selection !== selectionVersion ||
                conversationId !== activeConversationId) {

                return;
            }

            const previousHeight =
                chatMessages.scrollHeight;

            const previousTop =
                chatMessages.scrollTop;

            const older = Array.isArray(data.messages)
                ? data.messages
                : [];

            older.forEach(message => {
                messages.set(message.id, message);
            });

            hasOlderMessages = older.length === 50;

            renderMessages(false);

            chatMessages.scrollTop =
                previousTop +
                chatMessages.scrollHeight -
                previousHeight;

        } catch (error) {
            if (selection === selectionVersion) {
                setFeedback(error.message, true);
            }
        } finally {
            if (selection === selectionVersion) {
                loadingOlder = false;

                loadOlderButton.disabled = false;
            }
        }
    }

    // ==========================================
    // SEND MESSAGE
    // ==========================================

    async function sendMessage(event) {
        event.preventDefault();

        if (!activeConversationId || sending) {
            return;
        }

        const content = messageInput.value.trim();

        if (!content || content.length > 4000) {
            return;
        }

        const conversationId = activeConversationId;

        const selection = selectionVersion;

        sending = true;

        updateComposer();

        setFeedback(T(
            "Sending...",
            "Envoi en cours..."
        ));

        try {
            const data = await postForm(
                root.dataset.sendUrl,
                {
                    conversationId,
                    content
                }
            );

            if (drafts.get(conversationId)?.trim() === content) {
                drafts.delete(conversationId);
            }

            if (selection === selectionVersion &&
                conversationId === activeConversationId) {

                if (messageInput.value.trim() === content) {
                    messageInput.value = "";
                }

                if (data.message) {
                    messages.set(
                        data.message.id,
                        data.message
                    );
                }

                renderMessages(true);

                setFeedback("");
            }

            refreshMessenger();

        } catch (error) {
            if (selection === selectionVersion) {
                setFeedback(error.message, true);
            }
        } finally {
            sending = false;

            updateComposer();
        }
    }

    // ==========================================
    // MARK VISIBLE MESSAGES AS READ
    // ==========================================

    async function markVisibleMessagesAsRead() {
        if (!activeConversationId ||
            document.visibilityState !== "visible" ||
            !isNearBottom()) {

            return;
        }

        const unread = Array.from(messages.values())
            .filter(message =>
                Number(message.senderMemberId) !== memberId &&
                !message.readAtUtc
            );

        if (unread.length === 0) return;

        const throughMessageId = Math.max(
            ...unread.map(message => message.id)
        );

        if (throughMessageId <= lastReadRequested) {
            return;
        }

        const conversationId = activeConversationId;

        const selection = selectionVersion;

        lastReadRequested = throughMessageId;

        try {
            await postForm(
                root.dataset.readUrl,
                {
                    conversationId,
                    throughMessageId
                }
            );
        } catch {
            if (selection === selectionVersion &&
                lastReadRequested === throughMessageId) {

                lastReadRequested = 0;
            }
        }
    }

    // ==========================================
    // REFRESH MESSENGER
    // ==========================================

    async function refreshMessenger() {
        if (refreshing) {
            refreshAgain = true;

            return;
        }

        refreshing = true;

        try {
            await loadInbox();

            if (activeConversationId) {
                await loadMessages();
            }
        } catch (error) {
            setFeedback(error.message, true);
        } finally {
            refreshing = false;

            if (refreshAgain) {
                refreshAgain = false;

                refreshMessenger();
            }
        }
    }

    // ==========================================
    // SIGNALR REAL-TIME CONNECTION
    // ==========================================

    function scheduleReconnect() {
        if (reconnectTimer) return;

        reconnectTimer = window.setTimeout(() => {
            reconnectTimer = null;

            startConnection();
        }, 10000);
    }

    async function startConnection() {
        if (!window.signalR) {
            chatStatus.textContent =
                root.dataset.disconnectedLabel;

            return;
        }

        if (connectionStarting) return;

        if (!connection) {
            connection = new signalR.HubConnectionBuilder()
                .withUrl(root.dataset.hubUrl)
                .withAutomaticReconnect([
                    0,
                    2000,
                    10000,
                    30000
                ])
                .configureLogging(
                    signalR.LogLevel.Warning
                )
                .build();

            connection.on("InboxChanged", () => {
                refreshMessenger();
            });

            connection.onreconnecting(() => {
                chatStatus.textContent =
                    root.dataset.reconnectingLabel;
            });

            connection.onreconnected(() => {
                chatStatus.textContent =
                    root.dataset.connectionLabel;

                refreshMessenger();
            });

            connection.onclose(() => {
                chatStatus.textContent =
                    root.dataset.disconnectedLabel;

                scheduleReconnect();
            });
        }

        if (connection.state !==
            signalR.HubConnectionState.Disconnected) {

            return;
        }

        connectionStarting = true;

        try {
            await connection.start();

            chatStatus.textContent =
                root.dataset.connectionLabel;

            refreshMessenger();

        } catch {
            chatStatus.textContent =
                root.dataset.disconnectedLabel;

            scheduleReconnect();

        } finally {
            connectionStarting = false;
        }
    }

    // ==========================================
    // EVENT LISTENERS
    // ==========================================

    conversationSearch.addEventListener(
        "input",
        renderConversations
    );

    messageInput.addEventListener(
        "input",
        updateComposer
    );

    messageForm.addEventListener(
        "submit",
        sendMessage
    );

    loadOlderButton.addEventListener(
        "click",
        loadOlderMessages
    );

    messageInput.addEventListener("keydown", event => {
        if (event.key === "Enter" &&
            !event.shiftKey &&
            !event.isComposing &&
            !sendButton.disabled) {

            event.preventDefault();

            messageForm.requestSubmit();
        }
    });

    chatMessages.addEventListener(
        "scroll",
        markVisibleMessagesAsRead
    );

    document.addEventListener("visibilitychange", () => {
        if (document.visibilityState === "visible") {
            refreshMessenger();
        }
    });

    // ==========================================
    // FALLBACK REFRESH
    // If SignalR is temporarily unavailable.
    // ==========================================

    window.setInterval(() => {
        if (document.visibilityState === "visible") {
            refreshMessenger();
        }
    }, 15000);

    // ==========================================
    // INITIALIZE MESSENGER
    // ==========================================

    async function initialize() {
        try {
            await loadInbox();

            if (activeConversationId) {
                await selectConversation(
                    activeConversationId
                );
            }

            await startConnection();

        } catch (error) {
            setFeedback(error.message, true);

            chatStatus.textContent =
                root.dataset.disconnectedLabel;
        }
    }

    initialize();

})();