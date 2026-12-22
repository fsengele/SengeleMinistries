
/* =========================================================
   SENGELE INTELLIGENCE
   HOPE - PRAYER - THE WORD
   AI Assistant Application
   ========================================================= */

(() => {
    "use strict";

    const app = document.getElementById("aiApp");

    if (!app) return;

    // =====================================================
    // CONFIGURATION
    // =====================================================

    const isFrench = app.dataset.language === "fr";
    const isEnabled = app.dataset.enabled === "true";
    const chatUrl = app.dataset.chatUrl;
    const maxLength = 2000;

    const T = (en, fr) => isFrench ? fr : en;

    // =====================================================
    // HTML ELEMENTS
    // =====================================================

    const elements = {
        sidebar: document.getElementById("aiSidebar"),
        sidebarOverlay: document.getElementById("sidebarOverlay"),
        openSidebar: document.getElementById("openSidebar"),
        closeSidebar: document.getElementById("closeSidebar"),

        newChat: document.getElementById("newChatButton"),
        explore: document.getElementById("exploreButton"),

        themeToggle: document.getElementById("themeToggle"),
        themeIcon: document.getElementById("themeIcon"),
        themeLabel: document.getElementById("themeLabel"),

        workspace: document.getElementById("chatWorkspace"),
        welcome: document.getElementById("welcomeScreen"),
        messages: document.getElementById("chatMessages"),
        typing: document.getElementById("typingIndicator"),

        form: document.getElementById("chatForm"),
        input: document.getElementById("messageInput"),
        send: document.getElementById("sendButton"),
        count: document.getElementById("characterCount"),
        consent: document.getElementById("adultConsent"),
        error: document.getElementById("chatError"),

        token: app.querySelector(
            'input[name="__RequestVerificationToken"]'
        )
    };

    const promptButtons =
        app.querySelectorAll(".prompt-button");

    const mobileMedia =
        window.matchMedia("(max-width: 760px)");

    let isLoading = false;
    let activeRequest = null;
    let conversationVersion = 0;
    const conversationHistory = [];
    const maxHistoryMessages = 10;
    const maxHistoryCharacters = 12000;

    function rememberExchange(message, answer) {
        conversationHistory.push(
            { role: "user", content: message },
            { role: "model", content: answer.slice(0, 8000) }
        );

        while (conversationHistory.length > maxHistoryMessages ||
            conversationHistory.reduce((total, item) =>
                total + item.content.length, 0) > maxHistoryCharacters) {
            conversationHistory.splice(0, 2);
        }
    }

    // =====================================================
    // ERROR HANDLING
    // =====================================================

    function showError(message) {
        elements.error.textContent = message;
        elements.error.hidden = false;
    }

    function clearError() {
        elements.error.textContent = "";
        elements.error.hidden = true;
    }

    // =====================================================
    // CONSENT AND INPUT STATE
    // =====================================================

    function hasConsent() {
        return isEnabled &&
            elements.consent?.checked === true;
    }

    function updateInputState() {
        const allowed = hasConsent();
        const length = elements.input.value.length;
        const message = elements.input.value.trim();

        elements.input.disabled =
            !allowed || isLoading;

        elements.send.disabled =
            !allowed ||
            isLoading ||
            message.length === 0 ||
            length > maxLength;

        elements.count.textContent =
            `${length} / ${maxLength}`;
    }

    function resizeInput() {
        elements.input.style.height = "auto";

        elements.input.style.height =
            Math.min(
                Math.max(elements.input.scrollHeight, 70),
                180
            ) + "px";
    }

    function handleConsent() {
        clearError();

        if (!hasConsent()) {
            conversationVersion++;
            conversationHistory.length = 0;
            elements.messages.replaceChildren();
            elements.messages.hidden = true;
            elements.welcome.hidden = false;

            if (activeRequest) {
                activeRequest.abort();
                activeRequest = null;
            }

            setLoading(false);
            elements.input.value = "";
        }

        updateInputState();
        resizeInput();

        if (hasConsent()) {
            elements.input.focus();
        }
    }

    // =====================================================
    // SIDEBAR
    // =====================================================

    function updateSidebarAccessibility() {
        const expanded = mobileMedia.matches
            ? app.classList.contains("sidebar-open")
            : !app.classList.contains("sidebar-collapsed");

        elements.openSidebar.setAttribute(
            "aria-expanded",
            String(expanded)
        );

        elements.sidebar.inert = !expanded;
    }

    function closeMobileSidebar(restoreFocus = false) {
        app.classList.remove("sidebar-open");
        elements.sidebarOverlay.hidden = true;

        if (mobileMedia.matches && restoreFocus) {
            elements.openSidebar.focus();
        }

        updateSidebarAccessibility();
    }

    function toggleSidebar() {
        if (mobileMedia.matches) {
            const opened =
                app.classList.toggle("sidebar-open");

            elements.sidebarOverlay.hidden = !opened;

            updateSidebarAccessibility();

            if (opened) {
                elements.closeSidebar.focus();
            } else {
                elements.openSidebar.focus();
            }
        } else {
            app.classList.toggle("sidebar-collapsed");
            updateSidebarAccessibility();
        }
    }

    // =====================================================
    // LIGHT AND DARK THEME
    // =====================================================

    function setTheme(theme) {
        const selectedTheme =
            theme === "light" ? "light" : "dark";

        document.documentElement.dataset.theme =
            selectedTheme;

        const isDark = selectedTheme === "dark";

        elements.themeIcon.textContent =
            isDark ? "☼" : "☾";

        elements.themeLabel.textContent = isDark
            ? T("Light mode", "Mode clair")
            : T("Dark mode", "Mode sombre");

        elements.themeToggle.setAttribute(
            "aria-pressed",
            String(!isDark)
        );

        try {
            localStorage.setItem(
                "sengele-ai-theme",
                selectedTheme
            );
        } catch {
            // Theme storage is optional.
        }
    }

    function initializeTheme() {
        let savedTheme = "dark";

        try {
            savedTheme =
                localStorage.getItem(
                    "sengele-ai-theme"
                ) || "dark";
        } catch {
            // Use the default theme.
        }

        setTheme(savedTheme);
    }

    function toggleTheme() {
        const current =
            document.documentElement.dataset.theme;

        setTheme(
            current === "dark" ? "light" : "dark"
        );
    }

    // =====================================================
    // CONVERSATION DISPLAY
    // =====================================================

    function scrollToLatest() {
        requestAnimationFrame(() => {
            const reduceMotion = window.matchMedia(
                "(prefers-reduced-motion: reduce)"
            ).matches;

            const target = !elements.typing.hidden
                ? elements.typing
                : elements.messages.lastElementChild;

            target?.scrollIntoView({
                behavior: reduceMotion ? "auto" : "smooth",
                block: "nearest"
            });
        });
    }

    function createMessage(role, text) {
        const isUser = role === "user";

        const article = document.createElement("article");

        article.className = isUser
            ? "chat-message user-message"
            : "chat-message assistant-message";

        const avatar = document.createElement("div");

        avatar.className = "message-avatar";
        avatar.textContent = isUser ? "U" : "SM";
        avatar.setAttribute("aria-hidden", "true");

        const content = document.createElement("div");

        content.className = "message-content";

        const author = document.createElement("div");

        author.className = "message-author";

        author.textContent = isUser
            ? T("You", "Vous")
            : "Sengele Intelligence";

        const messageText = document.createElement("div");

        messageText.className = "message-text";

        // Security: never render AI responses as raw HTML.
        messageText.textContent = text;

        content.appendChild(author);
        content.appendChild(messageText);

        if (!isUser) {
            const actions = document.createElement("div");

            actions.className = "message-actions";

            const copyButton =
                document.createElement("button");

            copyButton.type = "button";
            copyButton.className = "copy-button";

            copyButton.textContent =
                T("Copy response", "Copier la réponse");

            copyButton.addEventListener(
                "click",
                async () => {
                    try {
                        await navigator.clipboard.writeText(text);

                        copyButton.textContent =
                            T("Copied", "Copié");

                        setTimeout(() => {
                            copyButton.textContent = T(
                                "Copy response",
                                "Copier la réponse"
                            );
                        }, 2000);

                    } catch {
                        copyButton.textContent = T(
                            "Copy unavailable",
                            "Copie indisponible"
                        );
                    }
                }
            );

            actions.appendChild(copyButton);
            content.appendChild(actions);
        }

        article.appendChild(avatar);
        article.appendChild(content);

        return article;
    }

    function addMessage(role, text) {
        elements.welcome.hidden = true;
        elements.messages.hidden = false;

        elements.messages.appendChild(
            createMessage(role, text)
        );

        scrollToLatest();
    }

    // =====================================================
    // LOADING STATE
    // =====================================================

    function setLoading(value) {
        isLoading = value;

        elements.typing.hidden = !value;

        elements.form.setAttribute(
            "aria-busy",
            String(value)
        );

        updateInputState();

        if (value) {
            scrollToLatest();
        }
    }

    // =====================================================
    // SEND MESSAGE TO AI CONTROLLER
    // =====================================================

    async function sendMessage() {
        clearError();

        if (!hasConsent()) {
            showError(T(
                "Please confirm the privacy notice first.",
                "Veuillez d'abord accepter l'avertissement de confidentialité."
            ));

            return;
        }

        if (isLoading) return;

        const message = elements.input.value.trim();

        if (!message) return;

        if (message.length > maxLength) {
            showError(T(
                "Your message is too long.",
                "Votre message est trop long."
            ));

            return;
        }

        if (!chatUrl || !elements.token?.value) {
            showError(T(
                "The assistant configuration is incomplete.",
                "La configuration de l'assistant est incomplète."
            ));

            return;
        }

        const requestVersion = conversationVersion;

        const controller = new AbortController();

        activeRequest = controller;

        let timedOut = false;

        const timeout = setTimeout(() => {
            timedOut = true;
            controller.abort();
        }, 75000);

        addMessage("user", message);

        elements.input.value = "";

        resizeInput();
        setLoading(true);

        try {
            const response = await fetch(chatUrl, {
                method: "POST",

                credentials: "same-origin",

                headers: {
                    "Content-Type": "application/json",

                    "Accept": "application/json",

                    "RequestVerificationToken":
                        elements.token.value
                },

                body: JSON.stringify({
                    message: message,
                    history: conversationHistory
                }),

                signal: controller.signal
            });

            if (requestVersion !== conversationVersion) {
                return;
            }

            let data = null;

            const contentType =
                response.headers.get("content-type") || "";

            if (contentType.includes("application/json")) {
                data = await response.json();
            }

            if (requestVersion !== conversationVersion) {
                return;
            }

            if (response.status === 429) {
                showError(T(
                    "Too many requests. Please wait before trying again.",
                    "Trop de requêtes. Veuillez patienter avant de réessayer."
                ));

                return;
            }

            if (response.status === 400) {
                showError(T(
                    "The request could not be validated. Please refresh the page and try again.",
                    "La requête n'a pas pu être validée. Actualisez la page et réessayez."
                ));

                return;
            }

            if (!response.ok || data?.success !== true) {
                showError(
                    typeof data?.message === "string"
                        ? data.message
                        : T(
                            "The assistant is temporarily unavailable.",
                            "L'assistant est temporairement indisponible."
                        )
                );

                return;
            }

            if (
                typeof data.message !== "string" ||
                !data.message.trim()
            ) {
                showError(T(
                    "No response was received.",
                    "Aucune réponse n'a été reçue."
                ));

                return;
            }

            addMessage("assistant", data.message);
            rememberExchange(message, data.message);

        } catch (error) {
            if (requestVersion !== conversationVersion) {
                return;
            }

            if (error.name === "AbortError") {
                if (timedOut) {
                    showError(T(
                        "The request took too long. Please try again.",
                        "La requête a pris trop de temps. Veuillez réessayer."
                    ));
                }

                return;
            }

            showError(T(
                "Unable to connect to the assistant. Please try again.",
                "Impossible de se connecter à l'assistant. Veuillez réessayer."
            ));

        } finally {
            clearTimeout(timeout);

            if (requestVersion === conversationVersion) {
                activeRequest = null;

                setLoading(false);

                if (hasConsent()) {
                    elements.input.focus({
                        preventScroll: true
                    });
                }
            }
        }
    }

    // =====================================================
    // NEW CONVERSATION
    // =====================================================

    function newConversation() {
        conversationVersion++;
        conversationHistory.length = 0;

        if (activeRequest) {
            activeRequest.abort();
            activeRequest = null;
        }

        elements.messages.replaceChildren();

        elements.messages.hidden = true;
        elements.welcome.hidden = false;

        elements.input.value = "";

        clearError();
        setLoading(false);
        resizeInput();

        closeMobileSidebar();

        window.scrollTo({
            top: 0,
            behavior: "auto"
        });

        if (hasConsent()) {
            elements.input.focus({
                preventScroll: true
            });
        }
    }

    // =====================================================
    // SUGGESTED QUESTIONS
    // =====================================================

    function selectPrompt(prompt) {
        if (!isEnabled) {
            showError(T(
                "Sengele Intelligence is currently under development.",
                "Sengele Intelligence est actuellement en développement."
            ));

            elements.error.scrollIntoView({
                block: "nearest"
            });

            return;
        }

        if (!hasConsent()) {
            showError(T(
                "Please confirm the privacy notice before using the assistant.",
                "Veuillez accepter l'avertissement de confidentialité avant d'utiliser l'assistant."
            ));

            closeMobileSidebar();

            elements.consent?.focus();

            return;
        }

        if (isLoading) return;

        clearError();

        elements.input.value =
            prompt.slice(0, maxLength);

        closeMobileSidebar();

        resizeInput();
        updateInputState();

        elements.input.focus();
    }

    // =====================================================
    // EVENT LISTENERS
    // =====================================================

    elements.form.addEventListener("submit", event => {
        event.preventDefault();

        sendMessage();
    });

    elements.input.addEventListener("input", () => {
        resizeInput();
        updateInputState();
    });

    elements.input.addEventListener("keydown", event => {
        if (
            event.key === "Enter" &&
            !event.shiftKey &&
            !event.isComposing &&
            !mobileMedia.matches
        ) {
            event.preventDefault();

            if (!elements.send.disabled) {
                sendMessage();
            }
        }
    });

    elements.consent?.addEventListener(
        "change",
        handleConsent
    );

    elements.newChat.addEventListener(
        "click",
        newConversation
    );

    elements.explore.addEventListener(
        "click",
        newConversation
    );

    elements.openSidebar.addEventListener(
        "click",
        toggleSidebar
    );

    elements.closeSidebar.addEventListener(
        "click",
        () => closeMobileSidebar(true)
    );

    elements.sidebarOverlay.addEventListener(
        "click",
        () => closeMobileSidebar(true)
    );

    elements.themeToggle.addEventListener(
        "click",
        toggleTheme
    );

    promptButtons.forEach(button => {
        button.addEventListener("click", () => {
            const prompt = button.dataset.prompt;

            if (prompt) {
                selectPrompt(prompt);
            }
        });
    });

    document.addEventListener("keydown", event => {
        if (
            event.key === "Escape" &&
            app.classList.contains("sidebar-open")
        ) {
            closeMobileSidebar(true);
        }
    });

    mobileMedia.addEventListener("change", () => {
        closeMobileSidebar();
        updateSidebarAccessibility();
    });

    // =====================================================
    // INITIALIZE APPLICATION
    // =====================================================

    initializeTheme();
    updateSidebarAccessibility();
    updateInputState();
    resizeInput();

})();
