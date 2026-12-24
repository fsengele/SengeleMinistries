
(() => {
    "use strict";

    // ==========================================
    // SENGELE INTELLIGENCE INSPIRATION
    // ==========================================

    function initializeInspiration(section) {

        const context = section.dataset.context || "General";
        const language = section.dataset.language || "en";
        const endpoint = section.dataset.endpoint;
        const isFrench = language === "fr";

        const interval = Math.max(
            5000,
            Number(section.dataset.interval) || 20000
        );

        const title = section.querySelector(
            "[data-inspiration-title]"
        );

        const content = section.querySelector(
            "[data-inspiration-content]"
        );

        const reference = section.querySelector(
            "[data-inspiration-reference]"
        );

        const category = section.querySelector(
            "[data-inspiration-category]"
        );

        const previous = section.querySelector(
            "[data-inspiration-prev]"
        );

        const next = section.querySelector(
            "[data-inspiration-next]"
        );

        const dots = section.querySelector(
            "[data-inspiration-dots]"
        );

        const toggle = section.querySelector(
            "[data-inspiration-toggle]"
        );

        const body = section.querySelector(
            ".sm-inspiration-body"
        );

        if (!endpoint || !title || !content ||
            !reference || !category) {
            return;
        }

        let messages = [];
        let currentIndex = 0;
        let rotationTimer = null;
        let loading = false;
        let reading = false;
        let transition = null;
        let transitionVersion = 0;

        const reducedMotion = window.matchMedia(
            "(prefers-reduced-motion: reduce)"
        );

        let paused = reducedMotion.matches;

        // ==========================================
        // CATEGORY TRANSLATION
        // ==========================================

        function getCategoryLabel(value) {

            if (value === "Prayer") {
                return isFrench ? "LA PRIÈRE" : "PRAYER";
            }

            if (value === "Hope") {
                return isFrench ? "L'ESPÉRANCE" : "HOPE";
            }

            return "INSPIRATION";
        }

        // ==========================================
        // DISPLAY CURRENT MESSAGE
        // ==========================================

        function renderMessage() {

            if (messages.length === 0) {
                section.hidden = true;
                return;
            }

            const message = messages[currentIndex];

            title.textContent = message.title || "";
            content.textContent = message.content || "";
            reference.textContent = message.bibleReference || "";

            category.textContent = getCategoryLabel(
                message.category
            );

            section.dataset.category =
                message.category || "";

            section.hidden = false;

            if (previous) {
                previous.disabled = messages.length < 2;
            }

            if (next) {
                next.disabled = messages.length < 2;
            }

            if (toggle) {
                toggle.disabled = messages.length < 2;
            }

            updateDots();
            updateToggle();
        }

        // ==========================================
        // CINEMATIC TRANSITIONS
        // ==========================================

        function cancelTransition() {

            transitionVersion++;

            if (transition) {
                transition.cancel();
                transition = null;
            }
        }

        async function showMessage(index, direction = 1) {

            if (messages.length < 2 ||
                index < 0 ||
                index >= messages.length ||
                index === currentIndex) {
                return;
            }

            cancelTransition();

            const version = transitionVersion;

            if (!body ||
                reducedMotion.matches ||
                typeof body.animate !== "function") {

                currentIndex = index;
                renderMessage();
                return;
            }

            try {

                // Disappearance of the current inspiration.

                transition = body.animate(
                    [
                        {
                            opacity: 1,
                            transform: "translateX(0)",
                            filter: "blur(0px)"
                        },
                        {
                            opacity: 0,
                            transform: `translateX(${-direction * 28}px)`,
                            filter: "blur(3px)"
                        }
                    ],
                    {
                        duration: 650,
                        easing: "ease-in",
                        fill: "forwards"
                    }
                );

                await transition.finished;

                if (version !== transitionVersion) {
                    return;
                }

                currentIndex = index;

                renderMessage();

                transition.cancel();

                // Cinematic appearance of the new inspiration.

                transition = body.animate(
                    [
                        {
                            opacity: 0,
                            transform: `translateX(${direction * 28}px)`,
                            filter: "blur(3px)"
                        },
                        {
                            opacity: 1,
                            transform: "translateX(0)",
                            filter: "blur(0px)"
                        }
                    ],
                    {
                        duration: 1100,
                        easing: "cubic-bezier(.22, 1, .36, 1)",
                        fill: "both"
                    }
                );

                await transition.finished;

            } catch (error) {

                if (error.name !== "AbortError") {

                    console.warn(
                        "Sengele Inspiration animation:",
                        error
                    );
                }

            } finally {

                if (version === transitionVersion) {

                    if (transition) {
                        transition.cancel();
                    }

                    transition = null;
                }
            }
        }

        // ==========================================
        // NAVIGATION DOTS
        // ==========================================

        function buildDots() {

            if (!dots) return;

            dots.replaceChildren();

            if (messages.length < 2) return;

            messages.forEach((message, index) => {

                const button = document.createElement("button");

                button.type = "button";
                button.className = "sm-inspiration-dot";

                button.setAttribute(
                    "aria-label",
                    `Inspiration ${index + 1}`
                );

                button.addEventListener("click", async () => {

                    stopRotation();

                    await showMessage(
                        index,
                        index >= currentIndex ? 1 : -1
                    );

                    startRotation();
                });

                dots.appendChild(button);
            });

            updateDots();
        }

        function updateDots() {

            if (!dots) return;

            Array.from(dots.children).forEach(
                (button, index) => {

                    const active = index === currentIndex;

                    button.classList.toggle(
                        "active",
                        active
                    );

                    button.setAttribute(
                        "aria-current",
                        active ? "true" : "false"
                    );
                }
            );
        }

        // ==========================================
        // MESSAGE NAVIGATION
        // ==========================================

        async function nextMessage() {

            if (messages.length < 2) return;

            await showMessage(
                (currentIndex + 1) % messages.length,
                1
            );
        }

        async function previousMessage() {

            if (messages.length < 2) return;

            await showMessage(
                (currentIndex - 1 + messages.length)
                % messages.length,
                -1
            );
        }

        // ==========================================
        // AUTOMATIC ROTATION
        // ==========================================

        function stopRotation() {

            if (rotationTimer !== null) {

                window.clearTimeout(rotationTimer);

                rotationTimer = null;
            }
        }

        function startRotation() {

            stopRotation();

            if (paused ||
                reading ||
                document.hidden ||
                messages.length < 2) {
                return;
            }

            rotationTimer = window.setTimeout(
                async () => {

                    rotationTimer = null;

                    if (paused ||
                        reading ||
                        document.hidden) {
                        return;
                    }

                    await nextMessage();

                    startRotation();

                },
                interval
            );
        }

        // ==========================================
        // PAUSE AND PLAY
        // ==========================================

        function updateToggle() {

            if (!toggle) return;

            toggle.textContent = paused
                ? toggle.dataset.playLabel ||
                (isFrench ? "Continuer" : "Play")
                : toggle.dataset.pauseLabel || "Pause";

            toggle.setAttribute(
                "aria-pressed",
                paused ? "true" : "false"
            );
        }

        // ==========================================
        // LOAD PUBLISHED INSPIRATIONS
        // ==========================================

        async function loadMessages() {

            if (loading) return;

            loading = true;

            try {

                const url = new URL(
                    endpoint,
                    window.location.origin
                );

                url.searchParams.set(
                    "context",
                    context
                );

                const response = await fetch(url, {

                    method: "GET",
                    credentials: "same-origin",
                    cache: "no-store",

                    headers: {
                        "Accept": "application/json"
                    }
                });

                if (!response.ok) {

                    throw new Error(
                        "Unable to load inspirations."
                    );
                }

                const result = await response.json();

                if (!result.success ||
                    !Array.isArray(result.messages)) {
                    return;
                }

                stopRotation();
                cancelTransition();

                const currentId =
                    messages[currentIndex]?.id;

                messages = result.messages.filter(
                    message =>
                        message &&
                        typeof message.title === "string" &&
                        typeof message.content === "string"
                );

                const savedIndex = messages.findIndex(
                    message => message.id === currentId
                );

                currentIndex =
                    savedIndex >= 0 ? savedIndex : 0;

                buildDots();

                renderMessage();

                startRotation();

            } catch (error) {

                console.warn(
                    "Sengele Inspiration:",
                    error.message
                );

            } finally {

                loading = false;
            }
        }

        // ==========================================
        // USER CONTROLS
        // ==========================================

        previous?.addEventListener("click", async () => {

            stopRotation();

            await previousMessage();

            startRotation();
        });

        next?.addEventListener("click", async () => {

            stopRotation();

            await nextMessage();

            startRotation();
        });

        toggle?.addEventListener("click", () => {

            paused = !paused;

            updateToggle();

            if (paused) {

                cancelTransition();

                stopRotation();

            } else {

                startRotation();
            }
        });

        // Pause while the visitor is reading.

        body?.addEventListener("mouseenter", () => {

            reading = true;

            cancelTransition();

            stopRotation();
        });

        body?.addEventListener("mouseleave", () => {

            reading = false;

            startRotation();
        });

        // Pause when the browser tab is hidden.

        document.addEventListener(
            "visibilitychange",
            () => {

                if (document.hidden) {

                    cancelTransition();

                    stopRotation();

                } else {

                    startRotation();

                    loadMessages();
                }
            }
        );

        // Accessibility: reduced motion preference.

        reducedMotion.addEventListener("change", event => {

            if (event.matches) {

                paused = true;

                cancelTransition();
            }

            updateToggle();

            startRotation();
        });

        // Refresh published messages every five minutes.

        window.setInterval(() => {

            if (!document.hidden) {

                loadMessages();
            }

        }, 300000);

        loadMessages();
    }

    // ==========================================
    // SHARE INSPIRATION
    // ==========================================

    function initializeSharing() {

        document.querySelectorAll(
            "[data-inspiration-share]"
        ).forEach(button => {

            button.addEventListener("click", async () => {

                const title = button.dataset.title || "";
                const content = button.dataset.content || "";
                const reference = button.dataset.reference || "";
                const messageId = button.dataset.messageId;

                const isFrench =
                    document.documentElement.lang
                        .toLowerCase().startsWith("fr");

                const attribution = isFrench
                    ? "Inspiration générée par l'IA"
                    : "AI-generated inspiration";

                const url = new URL(window.location.href);

                if (messageId) {

                    url.hash = `inspiration-${messageId}`;
                }

                const text = [
                    title,
                    content,
                    reference,
                    "Sengele Intelligence",
                    attribution
                ].join("\n\n");

                const originalLabel = button.textContent;

                try {

                    if (navigator.share) {

                        await navigator.share({

                            title,
                            text,
                            url: url.href
                        });

                    } else if (navigator.clipboard) {

                        await navigator.clipboard.writeText(
                            `${text}\n\n${url.href}`
                        );

                        button.textContent = isFrench
                            ? "Copié !"
                            : "Copied!";

                        window.setTimeout(() => {

                            button.textContent = originalLabel;

                        }, 2000);

                    } else {

                        window.prompt(

                            isFrench
                                ? "Copiez cette inspiration :"
                                : "Copy this inspiration:",

                            `${text}\n\n${url.href}`
                        );
                    }

                } catch (error) {

                    if (error.name !== "AbortError") {

                        window.prompt(

                            isFrench
                                ? "Copiez cette inspiration :"
                                : "Copy this inspiration:",

                            `${text}\n\n${url.href}`
                        );
                    }
                }
            });
        });
    }

    // ==========================================
    // INITIALIZATION
    // ==========================================

    function initialize() {

        document.querySelectorAll(
            "[data-inspiration]"
        ).forEach(initializeInspiration);

        initializeSharing();
    }

    if (document.readyState === "loading") {

        document.addEventListener(
            "DOMContentLoaded",
            initialize
        );

    } else {

        initialize();
    }

})();

