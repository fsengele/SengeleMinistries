/*
 * Sengele Ministries PWA
 * Service Worker - Version 4
 *
 * Prayer & Hope
 * Community Messenger Push Notifications
 *
 * No caching of member information,
 * passwords, payments, or private pages.
 */

// ==========================================
// INSTALL SERVICE WORKER
// ==========================================

self.addEventListener("install", (event) => {

    console.log(
        "Sengele Ministries Service Worker installed"
    );

    event.waitUntil(self.skipWaiting());
});

// ==========================================
// ACTIVATE SERVICE WORKER
// ==========================================

self.addEventListener("activate", (event) => {

    console.log(
        "Sengele Ministries Service Worker activated"
    );

    event.waitUntil(self.clients.claim());
});

// ==========================================
// RECEIVE PUSH NOTIFICATIONS
// ==========================================

self.addEventListener("push", (event) => {

    event.waitUntil((async () => {

        if (!event.data) {
            return;
        }

        let payload;

        try {
            payload = event.data.json();
        } catch {
            return;
        }

        if (!payload ||
            payload.type !== "community-message") {
            return;
        }

        const isFrench =
            payload.language === "fr";

        const id = Number(payload.conversationId);

        const conversationId =
            Number.isSafeInteger(id) && id > 0
                ? id
                : null;

        await self.registration.showNotification(
            "Sengele Messenger",
            {
                body: isFrench
                    ? "Vous avez reçu un nouveau message."
                    : "You have received a new message.",

                icon: "/images/icons/icon-192.png",

                // Request an audible alert when supported.
                // Respect the operating system's notification controls.
                silent: false,

                // Alert again when replacing a notification for this chat.
                renotify: true,

                tag: conversationId
                    ? "sengele-chat-" + conversationId
                    : "sengele-messenger",

                data: {
                    type: "community-message",
                    conversationId
                }
            }
        );

    })());
});

// ==========================================
// OPEN MESSENGER FROM NOTIFICATION
// ==========================================

self.addEventListener("notificationclick", (event) => {

    event.notification.close();

    event.waitUntil((async () => {

        const data = event.notification.data;

        if (data?.type !== "community-message") {
            return;
        }

        // Match the authorized CommunityMessagingController route.
        const targetUrl = new URL(
            "/Community/Messenger",
            self.location.origin
        );

        const id = Number(data.conversationId);

        if (Number.isSafeInteger(id) && id > 0) {
            targetUrl.searchParams.set(
                "conversationId",
                String(id)
            );
        }

        const windows = await self.clients.matchAll({
            type: "window",
            includeUncontrolled: true
        });

        // Focus the correct conversation if already open.

        for (const client of windows) {

            if (client.url === targetUrl.href &&
                typeof client.focus === "function") {

                try {
                    await client.focus();

                    return;
                } catch {
                    // The existing window may have closed.
                    // Fall back to opening the Messenger page.
                }
            }
        }

        // Otherwise, open the Messenger page.
        // The server verifies the member and conversation access.

        await self.clients.openWindow(targetUrl.href);

    })());
});
