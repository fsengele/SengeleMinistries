/* =========================================================
   SENGELE MESSENGER GLOBAL - PRAYER & HOPE
   Web Push subscriptions and device privacy
   ========================================================= */

(() => {
    "use strict";

    const root = document.getElementById("smGlobalMessenger");
    const settings = document.getElementById("smGlobalPushSettings");
    const toggle = document.getElementById("smGlobalPushToggle");
    const toggleLabel = document.getElementById("smGlobalPushToggleLabel");
    const feedback = document.getElementById("smGlobalPushFeedback");

    const labels = root?.dataset || {};
    const french = labels.language === "fr";

    const text = (key, en, fr) =>
        labels[key] || (french ? fr : en);

    const messages = {
        enable: text("pushEnableLabel", "Enable notifications", "Activer les notifications"),
        disable: text("pushDisableLabel", "Disable notifications", "Désactiver les notifications"),
        enabled: text("pushEnabledLabel", "Notifications enabled on this device.", "Notifications activées sur cet appareil."),
        disabled: text("pushDisabledLabel", "Notifications disabled on this device.", "Notifications désactivées sur cet appareil."),
        working: text("pushWorkingLabel", "Please wait...", "Veuillez patienter..."),
        denied: text("pushDeniedLabel", "Notifications are blocked in your browser or device settings.", "Les notifications sont bloquées dans les réglages du navigateur ou de l’appareil."),
        unsupported: text("pushUnsupportedLabel", "Notifications are not supported on this device.", "Les notifications ne sont pas prises en charge sur cet appareil."),
        install: text("pushInstallLabel", "Add Sengele Ministries to your Home Screen to enable notifications.", "Ajoutez Sengele Ministries à votre écran d’accueil pour activer les notifications."),
        error: text("pushErrorLabel", "Unable to update notifications. Please try again.", "Impossible de modifier les notifications. Veuillez réessayer."),
        deviceLimit: text("pushDeviceLimitLabel", "You have reached the limit of 10 active devices.", "Vous avez atteint la limite de 10 appareils actifs.")
    };

    let registration = null;
    let applicationServerKey = null;
    let currentSubscription = null;
    let active = false;
    let busy = false;
    let loggingOut = false;

    const handledLogoutForms = new WeakSet();

    const csrfToken = root?.querySelector(
        'input[name="__RequestVerificationToken"]'
    )?.value || "";

    // ==========================================
    // HTTP REQUESTS
    // ==========================================

    class PushRequestError extends Error {
        constructor(status, code) {
            super("Community push request failed.");
            this.status = status;
            this.code = code;
        }
    }

    function sameOriginUrl(value) {
        if (!value) {
            throw new Error("Missing community push URL.");
        }

        const url = new URL(value, window.location.href);

        if (url.origin !== window.location.origin) {
            throw new Error("Invalid community push URL.");
        }

        return url.href;
    }

    async function requestJson(url, body, token, timeoutMs = 8000) {
        const controller = new AbortController();
        const timeout = window.setTimeout(
            () => controller.abort(), timeoutMs);

        try {
            const headers = { Accept: "application/json" };

            const options = {
                method: body === undefined ? "GET" : "POST",
                headers,
                credentials: "same-origin",
                cache: "no-store",
                redirect: "error",
                signal: controller.signal
            };

            if (body !== undefined) {
                if (!token) {
                    throw new Error("Missing request verification token.");
                }

                headers["Content-Type"] = "application/json";
                headers.RequestVerificationToken = token;
                options.body = JSON.stringify(body);
            }

            const response = await fetch(sameOriginUrl(url), options);

            let data = null;

            try {
                data = await response.json();
            } catch {
                // Do not expose HTML responses or server error details.
            }

            if (!response.ok || data?.success !== true) {
                throw new PushRequestError(
                    response.status, data?.code || "");
            }

            return data;
        } finally {
            window.clearTimeout(timeout);
        }
    }

    function saveSubscription(subscription) {
        return requestJson(
            labels.pushSubscribeUrl,
            subscription.toJSON(),
            csrfToken);
    }

    function revokeSubscription(subscription) {
        return requestJson(
            labels.pushUnsubscribeUrl,
            subscription ? { endpoint: subscription.endpoint } : {},
            csrfToken);
    }

    function decodePublicKey(value) {
        if (typeof value !== "string" ||
            !/^[A-Za-z0-9_-]{87}$/.test(value)) {
            throw new Error("Invalid application server key.");
        }

        const base64 = (value + "=")
            .replace(/-/g, "+")
            .replace(/_/g, "/");

        const raw = window.atob(base64);

        const bytes = Uint8Array.from(
            raw, character => character.charCodeAt(0));

        if (bytes.length !== 65 || bytes[0] !== 4) {
            throw new Error("Invalid application server key.");
        }

        return bytes;
    }

    function matchesApplicationKey(subscription) {
        const key = subscription?.options?.applicationServerKey;

        // Some browser implementations do not expose the stored key.
        if (!key) {
            return true;
        }

        const bytes = new Uint8Array(key);

        return bytes.length === applicationServerKey.length &&
            bytes.every((byte, index) =>
                byte === applicationServerKey[index]);
    }

    function deadline(promise, milliseconds) {
        let timer;

        return Promise.race([
            promise,
            new Promise((_, reject) => {
                timer = window.setTimeout(
                    () => reject(new Error("Community push timeout.")),
                    milliseconds);
            })
        ]).finally(() => window.clearTimeout(timer));
    }

    // ==========================================
    // BILINGUAL INTERFACE
    // ==========================================

    function showFeedback(message = "", state = "") {
        if (!feedback) {
            return;
        }

        feedback.textContent = message;
        feedback.dataset.state = state;
        feedback.hidden = !message;
    }

    function render() {
        if (!toggle || !toggleLabel) {
            return;
        }

        toggle.dataset.state = active ? "enabled" : "disabled";
        toggleLabel.textContent = busy
            ? messages.working
            : active ? messages.disable : messages.enable;

        toggle.disabled = busy || loggingOut ||
            !registration || !applicationServerKey;

        toggle.setAttribute("aria-busy", busy ? "true" : "false");
    }

    function setActive(value) {
        active = value;
        render();
    }

    function setBusy(value) {
        busy = value;
        render();
    }

    function isAppleMobile() {
        return /iPad|iPhone|iPod/i.test(navigator.userAgent || "") ||
            (navigator.platform === "MacIntel" &&
                navigator.maxTouchPoints > 1);
    }

    function isInstalledApp() {
        return navigator.standalone === true ||
            window.matchMedia("(display-mode: standalone)").matches;
    }

    function canUseWebPush() {
        return window.isSecureContext &&
            "serviceWorker" in navigator &&
            "PushManager" in window &&
            "Notification" in window;
    }

    // ==========================================
    // SUBSCRIPTION REVOCATION
    // ==========================================

    async function unsubscribeLocally(subscription) {
        if (!subscription) {
            return;
        }

        await subscription.unsubscribe();

        // A false return is harmless only if the subscription is gone.
        if (registration) {
            const remaining = await registration.pushManager.getSubscription();

            if (remaining && remaining.endpoint === subscription.endpoint) {
                throw new Error("Device subscription still exists.");
            }
        }
    }

    async function cleanSubscription(subscription, includeServer = true) {
        const results = await Promise.allSettled([
            includeServer ? revokeSubscription(subscription) : Promise.resolve(),
            unsubscribeLocally(subscription)
        ]);

        const serverRevoked = results[0].status === "fulfilled";
        const localRevoked = results[1].status === "fulfilled";

        if (localRevoked) {
            currentSubscription = null;
        }

        return { serverRevoked, localRevoked };
    }

    // ==========================================
    // OPT-IN - ONLY FROM A DIRECT USER GESTURE
    // ==========================================

    async function enableNotifications() {
        if (busy || loggingOut || !registration || !applicationServerKey) {
            return;
        }

        if (Notification.permission === "denied") {
            showFeedback(messages.denied, "error");
            return;
        }

        setBusy(true);
        showFeedback();

        let subscription = null;

        try {
            // Do not await any operation before subscribe().
            // iOS requires a direct click or tap for this call.
            subscription = await registration.pushManager.subscribe({
                userVisibleOnly: true,
                applicationServerKey
            });

            currentSubscription = subscription;

            if (loggingOut) {
                await cleanSubscription(subscription);
                return;
            }

            await saveSubscription(subscription);

            if (loggingOut) {
                await cleanSubscription(subscription);
                return;
            }

            markSynced();
            setActive(true);
            showFeedback(messages.enabled, "success");
        } catch (error) {
            if (subscription) {
                const cleanup = await cleanSubscription(subscription);

                if (!cleanup.localRevoked) {
                    registration = null;
                }
            }

            setActive(false);

            if (Notification.permission === "denied") {
                showFeedback(messages.denied, "error");
            } else if (error instanceof PushRequestError &&
                error.code === "device_limit") {
                showFeedback(messages.deviceLimit, "error");
            } else {
                showFeedback(messages.error, "error");
            }
        } finally {
            setBusy(false);
        }
    }

    // ==========================================
    // OPT-OUT
    // ==========================================

    async function disableNotifications() {
        if (busy || loggingOut) {
            return;
        }

        setBusy(true);
        showFeedback();

        try {
            const subscription = currentSubscription ||
                await registration.pushManager.getSubscription();

            const result = await cleanSubscription(subscription);

            if (!result.serverRevoked || !result.localRevoked) {
                // If local revocation fails, don't create a new subscription.
                if (!result.localRevoked) {
                    registration = null;
                }

                setActive(false);
                showFeedback(messages.error, "error");
                return;
            }

            clearSync();
            setActive(false);
            showFeedback(messages.disabled, "success");
        } catch {
            showFeedback(messages.error, "error");
        } finally {
            setBusy(false);
        }
    }

    // ==========================================
    // REFRESH AN EXISTING OPT-IN
    // ==========================================

    // Only a timestamp is kept in session storage. No endpoint, keys,
    // conversation details or private messages are stored there.

    const syncKey = "sengele.community-push.sync." +
        (labels.memberId || "") + "." + (labels.language || "en");

    function markSynced() {
        try {
            sessionStorage.setItem(syncKey, String(Date.now()));
        } catch {
            // Session storage may be unavailable.
        }
    }

    function clearSync() {
        try {
            sessionStorage.removeItem(syncKey);
        } catch {
            // Session storage may be unavailable.
        }
    }

    function shouldSync() {
        try {
            const lastSync = Number(sessionStorage.getItem(syncKey) || 0);
            return Date.now() - lastSync >= 30 * 60 * 1000;
        } catch {
            // Do not automatically post on every page without storage.
            return false;
        }
    }

    async function refreshExistingSubscription(subscription) {
        if (!shouldSync() || loggingOut) {
            return;
        }

        // Record the attempt to avoid repeated page-navigation requests.
        markSynced();

        try {
            await saveSubscription(subscription);

            if (loggingOut) {
                await cleanSubscription(subscription);
            }
        } catch (error) {
            if (error instanceof PushRequestError &&
                (error.code === "subscription_conflict" ||
                    error.code === "invalid_subscription")) {

                const cleanup = await cleanSubscription(subscription);

                if (!cleanup.localRevoked) {
                    registration = null;
                }

                clearSync();
                setActive(false);
                showFeedback(messages.error, "error");
            }
        }
    }

    // ==========================================
    // INITIALIZE WITHOUT REQUESTING PERMISSION
    // ==========================================

    async function initialize() {
        if (!root || !settings || !toggle || !toggleLabel || !feedback) {
            return;
        }

        let config;

        try {
            config = await requestJson(labels.pushConfigUrl);

            if (config.enabled !== true || loggingOut) {
                return;
            }

            applicationServerKey = decodePublicKey(config.publicKey);
        } catch {
            return;
        }

        settings.hidden = false;
        setBusy(true);

        try {
            if (isAppleMobile() && !isInstalledApp()) {
                showFeedback(messages.install);
                return;
            }

            if (!canUseWebPush()) {
                showFeedback(messages.unsupported);
                return;
            }

            // The existing PWA layout registers the service worker.
            // Do not register a second service worker.
            registration = await deadline(
                navigator.serviceWorker.ready, 12000);

            currentSubscription =
                await registration.pushManager.getSubscription();

            if (loggingOut) {
                return;
            }

            if (config.isSubscribed === true &&
                currentSubscription &&
                matchesApplicationKey(currentSubscription) &&
                Notification.permission === "granted") {

                setActive(true);
                await refreshExistingSubscription(currentSubscription);
            } else if (currentSubscription || config.isSubscribed === true) {
                // A subscription not associated with this authenticated
                // member must not be silently re-enabled on a shared device.
                const result = await cleanSubscription(currentSubscription);

                if (!result.localRevoked) {
                    registration = null;
                }

                clearSync();
                setActive(false);

                if (!result.serverRevoked || !result.localRevoked) {
                    showFeedback(messages.error, "error");
                }
            }

            if (Notification.permission === "denied") {
                showFeedback(messages.denied, "error");
            }
        } catch {
            registration = null;
            showFeedback(messages.error, "error");
        } finally {
            setBusy(false);
        }
    }

    if (toggle) {
        toggle.addEventListener("click", () => {
            if (active) {
                void disableNotifications();
            } else {
                void enableNotifications();
            }
        });
    }

    // ==========================================
    // PROTECT NOTIFICATIONS DURING LOGOUT
    // ==========================================

    let logoutChannel = null;

    if ("BroadcastChannel" in window) {
        try {
            logoutChannel = new BroadcastChannel(
                "sengele-community-push-logout");

            logoutChannel.onmessage = event => {
                if (event.data === "logout") {
                    loggingOut = true;
                    render();
                }
            };
        } catch {
            // Server-side revocation remains available.
        }
    }

    function getLogoutUrl(form) {
        if (!(form instanceof HTMLFormElement) ||
            form.method.toLowerCase() !== "post") {
            return null;
        }

        const url = new URL(form.action, window.location.href);

        if (url.origin !== window.location.origin ||
            !/\/Member\/Logout\/?$/i.test(url.pathname)) {
            return null;
        }

        return url;
    }

    async function revokeForLogout(form, logoutUrl) {
        if (!("serviceWorker" in navigator)) {
            return;
        }

        const currentRegistration =
            await navigator.serviceWorker.getRegistration();

        const subscription =
            await currentRegistration?.pushManager?.getSubscription();

        if (!subscription) {
            return;
        }

        const token = form.querySelector(
            'input[name="__RequestVerificationToken"]'
        )?.value || csrfToken;

        const fallbackUrl = new URL(logoutUrl.href);

        fallbackUrl.pathname = fallbackUrl.pathname.replace(
            /\/Member\/Logout\/?$/i, "/CommunityPush/Unsubscribe");

        fallbackUrl.search = "";
        fallbackUrl.hash = "";

        await Promise.allSettled([
            token ? requestJson(
                labels.pushUnsubscribeUrl || fallbackUrl.href,
                { endpoint: subscription.endpoint },
                token,
                2500) : Promise.resolve(),
            subscription.unsubscribe()
        ]);
    }

    document.addEventListener("submit", event => {
        if (event.defaultPrevented) {
            return;
        }

        const form = event.target;
        const logoutUrl = getLogoutUrl(form);

        if (!logoutUrl) {
            return;
        }

        if (handledLogoutForms.has(form)) {
            event.preventDefault();
            return;
        }

        handledLogoutForms.add(form);
        event.preventDefault();

        loggingOut = true;
        render();

        try {
            logoutChannel?.postMessage("logout");
        } catch {
            // The current tab still performs local revocation.
        }

        // Never prevent logout if Web Push is unavailable or fails.
        // MemberController also revokes the current device server-side.
        void deadline(revokeForLogout(form, logoutUrl), 3000)
            .catch(() => { })
            .finally(() => {
                clearSync();
                HTMLFormElement.prototype.submit.call(form);
            });
    });

    void initialize();

})();
