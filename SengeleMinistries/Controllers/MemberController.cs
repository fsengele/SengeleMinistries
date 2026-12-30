using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using SengeleMinistries.Data;
using SengeleMinistries.Models;
using SengeleMinistries.Services;
using System.Security.Cryptography;
using System.Text;

namespace SengeleMinistries.Controllers
{
    public class MemberController : Controller
    {
        private readonly ApplicationDbContext _db;
        private readonly IEmailSender _emailSender;
        private readonly IProfileImageStorage _profileImageStorage;
        private readonly ILogger<MemberController> _logger;
        private readonly IWebHostEnvironment _environment;

        private const string ProductionAccountLinkHost =
            "www.sengeleministries.com";

        public MemberController(
            ApplicationDbContext db,
            IEmailSender emailSender,
            IProfileImageStorage profileImageStorage,
            ILogger<MemberController> logger,
            IWebHostEnvironment environment)
        {
            _db = db;
            _emailSender = emailSender;
            _profileImageStorage = profileImageStorage;
            _logger = logger;
            _environment = environment;
        }


        // ==========================================
        // TRUSTED ACCOUNT EMAIL LINKS
        // ==========================================

        // Account tokens must never be sent to an origin derived
        // from untrusted request headers in production.
        private string? CreateTrustedAccountLink(
            string actionName,
            int memberId,
            string? token)
        {
            if (memberId <= 0 || string.IsNullOrWhiteSpace(token))
            {
                return null;
            }

            string trustedHost = ProductionAccountLinkHost;

            if (_environment.IsDevelopment())
            {
                // Preserve local HTTPS testing without allowing arbitrary
                // external hosts to receive confirmation or reset tokens.
                if (!Request.IsHttps)
                {
                    return null;
                }

                string requestHost = Request.Host.Host;

                if (string.Equals(
                        requestHost,
                        "localhost",
                        StringComparison.OrdinalIgnoreCase))
                {
                    trustedHost = "localhost";
                }
                else if (requestHost == "127.0.0.1")
                {
                    trustedHost = "127.0.0.1";
                }
                else if (requestHost == "::1" ||
                         requestHost == "[::1]")
                {
                    trustedHost = "[::1]";
                }
                else
                {
                    return null;
                }

                int? port = Request.Host.Port;

                if (port.HasValue)
                {
                    if (port.Value <= 0 || port.Value > 65535)
                    {
                        return null;
                    }

                    trustedHost += ":" + port.Value.ToString(
                        System.Globalization.CultureInfo.InvariantCulture);
                }
            }

            // Explicit scheme and host: production never trusts
            // Request.Host, Request.Scheme or forwarded host headers.
            return Url.Action(
                actionName,
                "Member",
                new
                {
                    memberId,
                    token
                },
                protocol: Uri.UriSchemeHttps,
                host: trustedHost);
        }


        // ==========================================
        // REGISTER - GET
        // ==========================================

        [HttpGet]
        public IActionResult Register()
        {
            return View();
        }


        // ==========================================
        // REGISTER - POST
        // ==========================================

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Register(
            RegistrationViewModel model,
            [FromForm] bool weeklyBlessingSubscribed = false)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }


            // ==========================================
            // CHECK IF EMAIL ALREADY EXISTS
            // ==========================================

            var exists = await _db.Members
                .FirstOrDefaultAsync(
                    m => m.Email == model.Email);


            if (exists != null)
            {
                ModelState.AddModelError(
                    string.Empty,
                    "A member with that email already exists.");

                return View(model);
            }


            // ==========================================
            // CREATE MEMBER
            // ==========================================

            var hasher =
                new Microsoft.AspNetCore.Identity
                    .PasswordHasher<Member>();


            var member = new Member
            {
                FirstName = model.FirstName,
                LastName = model.LastName,
                Email = model.Email,
                CreatedAt = DateTime.UtcNow,

                // Weekly blessing: explicit opt-in at registration.
                WeeklyBlessingSubscribed = weeklyBlessingSubscribed,

                WeeklyBlessingLanguage = weeklyBlessingSubscribed
                    ? (System.Globalization.CultureInfo.CurrentUICulture
                        .TwoLetterISOLanguageName == "fr" ? "fr" : "en")
                    : null,

                WeeklyBlessingSubscribedAtUtc = weeklyBlessingSubscribed
                    ? DateTime.UtcNow
                    : null,

                EmailConfirmed = false,

                EmailConfirmationToken =
                    Convert.ToHexString(
                        RandomNumberGenerator.GetBytes(32)),

                EmailConfirmationTokenExpiresAt =
                    DateTime.UtcNow.AddHours(24)
            };


            // ==========================================
            // HASH PASSWORD
            // ==========================================

            member.PasswordHash =
                hasher.HashPassword(
                    member,
                    model.Password);


            // ==========================================
            // SAVE MEMBER
            // ==========================================

            _db.Members.Add(member);

            await _db.SaveChangesAsync();


            // ==========================================
            // CREATE CONFIRMATION LINK
            // ==========================================

            var confirmationUrl =
                CreateTrustedAccountLink(
                    nameof(ConfirmEmail),
                    member.Id,
                    member.EmailConfirmationToken);


            // ==========================================
            // SEND CONFIRMATION EMAIL
            // ==========================================

            try
            {
                if (string.IsNullOrWhiteSpace(confirmationUrl))
                {
                    throw new InvalidOperationException(
                        "Unable to generate a trusted confirmation URL.");
                }

                var firstName =
                    System.Net.WebUtility.HtmlEncode(
                        member.FirstName);


                var safeConfirmationUrl =
                    System.Net.WebUtility.HtmlEncode(
                        confirmationUrl);


                var subject =
                    "Confirm your email — Sengele Ministries";


                var html = $@"
<div style='font-family:Arial,Helvetica,sans-serif;
            color:#222;
            line-height:1.6;
            max-width:650px;'>

    <h2 style='color:#111;'>
        SENGELE MINISTRIES
    </h2>

    <p>
        Hello {firstName},
    </p>

    <p>
        Thank you for creating your
        Sengele Ministries account.
    </p>

    <p>
        Please confirm your email address
        by clicking the button below.
    </p>

    <p style='margin:30px 0;'>

        <a href='{safeConfirmationUrl}'
           style='background:#111;
                  color:#ffffff;
                  padding:14px 24px;
                  text-decoration:none;
                  display:inline-block;
                  font-weight:600;'>

            CONFIRM MY EMAIL

        </a>

    </p>

    <p>
        This confirmation link will expire
        in 24 hours.
    </p>

    <p style='color:#666;'>
        If you did not create this account,
        you can ignore this email.
    </p>

</div>";


                await _emailSender.SendEmailAsync(
                    member.Email,
                    subject,
                    html);
            }
            catch (Exception ex)
            {
                // Member is already saved.
                // Email failure must not delete account.

                _logger.LogError(
                    ex,
                    "Error sending confirmation email " +
                    "for member {MemberId}",
                    member.Id);
            }


            // ==========================================
            // SUCCESS
            // ==========================================

            TempData["SuccessMessage"] =
                "Registration successful. " +
                "Please check your email to confirm your account.";


            return RedirectToAction("Login");
        }


        // ==========================================
        // CONFIRM EMAIL
        // ==========================================

        [HttpGet]
        public async Task<IActionResult> ConfirmEmail(
            int memberId,
            string? token)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                TempData["ErrorMessage"] =
                    "Invalid email confirmation link.";

                return RedirectToAction("Login");
            }


            var member = await _db.Members
                .FirstOrDefaultAsync(
                    m => m.Id == memberId);


            if (member == null)
            {
                TempData["ErrorMessage"] =
                    "Invalid email confirmation link.";

                return RedirectToAction("Login");
            }



            // ==========================================
            // PREVENT TOKEN REUSE
            // ==========================================

            if (member.EmailConfirmed)
            {
                TempData["ErrorMessage"] =
                    "This confirmation link has already been used " +
                    "or is no longer valid.";

                return RedirectToAction("Login");
            }



            // Check token
            if (string.IsNullOrWhiteSpace(
                    member.EmailConfirmationToken) ||
                !string.Equals(
                    member.EmailConfirmationToken,
                    token,
                    StringComparison.Ordinal))
            {
                TempData["ErrorMessage"] =
                    "Invalid email confirmation link.";

                return RedirectToAction("Login");
            }


            // Check expiration
            if (member.EmailConfirmationTokenExpiresAt == null ||
                member.EmailConfirmationTokenExpiresAt <
                    DateTime.UtcNow)
            {
                TempData["ErrorMessage"] =
                    "This email confirmation link has expired.";

                return RedirectToAction("Login");
            }


            // ==========================================
            // CONFIRM EMAIL
            // ==========================================

            member.EmailConfirmed = true;
            member.EmailConfirmationToken = null;
            member.EmailConfirmationTokenExpiresAt = null;

            await _db.SaveChangesAsync();


            TempData["SuccessMessage"] =
                "Your email has been confirmed successfully. " +
                "You may now log in.";


            return RedirectToAction("Login");
        }


        // ==========================================
        // RESEND CONFIRMATION EMAIL - GET
        // ==========================================

        [HttpGet]
        [AllowAnonymous]
        public IActionResult ResendConfirmation()
        {
            return View(new ResendConfirmationViewModel());
        }


        // ==========================================
        // RESEND CONFIRMATION EMAIL - POST
        // ==========================================

        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResendConfirmation(
            ResendConfirmationViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var email = model.Email.Trim();

            var member = await _db.Members
                .FirstOrDefaultAsync(m => m.Email == email);

            if (member != null && !member.EmailConfirmed)
            {
                // Generate a new confirmation token
                var token = Convert.ToHexString(
                    RandomNumberGenerator.GetBytes(32));

                member.EmailConfirmationToken = token;
                member.EmailConfirmationTokenExpiresAt =
                    DateTime.UtcNow.AddHours(24);

                await _db.SaveChangesAsync();

                // Create the confirmation URL
                var confirmationUrl = CreateTrustedAccountLink(
                    nameof(ConfirmEmail),
                    member.Id,
                    token);

                if (!string.IsNullOrWhiteSpace(confirmationUrl))
                {
                    try
                    {
                        var safeUrl =
                            System.Net.WebUtility.HtmlEncode(
                                confirmationUrl);

                        var subject =
                            "Confirm your email - Sengele Ministries";

                        var html = $@"
                            <div style='font-family:Arial,Helvetica,sans-serif;
                                        color:#222;line-height:1.6;'>
                                <h2>SENGELE MINISTRIES</h2>

                                <p>Hello,</p>

                                <p>
                                    Please confirm your email address
                                    by clicking the button below.
                                </p>

                                <p>
                                    <a href='{safeUrl}'
                                       style='background:#111;
                                              color:#fff;
                                              padding:14px 24px;
                                              text-decoration:none;
                                              display:inline-block;'>
                                        CONFIRM MY EMAIL
                                    </a>
                                </p>

                                <p>This link expires in 24 hours.</p>
                            </div>";

                        await _emailSender.SendEmailAsync(
                            member.Email,
                            subject,
                            html);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(
                            ex,
                            "Error resending confirmation email for member {MemberId}",
                            member.Id);
                    }
                }
            }

            // Same response whether the email exists or not
            TempData["SuccessMessage"] =
                "If your account needs confirmation, " +
                "a new confirmation link will be sent.";

            return RedirectToAction("Login");
        }


        // ==========================================
        // FORGOT PASSWORD - GET
        // ==========================================

        [HttpGet]
        [AllowAnonymous]
        public IActionResult ForgotPassword()
        {
            return View(new ForgotPasswordViewModel());
        }



        // ==========================================
        // FORGOT PASSWORD - POST
        // ==========================================

        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ForgotPassword(
            ForgotPasswordViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var email = model.Email.Trim();

            var member = await _db.Members
                .FirstOrDefaultAsync(m => m.Email == email);

            if (member != null)
            {




                // ==========================================
                // GENERATE SECURE RESET TOKEN
                // ==========================================

                var token = Convert.ToHexString(
                    RandomNumberGenerator.GetBytes(32));

                // Store only the token hash in database
                var tokenHash = SHA256.HashData(
                    Encoding.UTF8.GetBytes(token));

                member.PasswordResetToken =
                    Convert.ToHexString(tokenHash);

                // Token expires after 30 minutes
                member.PasswordResetTokenExpiresAt =
                    DateTime.UtcNow.AddMinutes(30);

                await _db.SaveChangesAsync();

                // ==========================================
                // CREATE PASSWORD RESET LINK
                // ==========================================

                var resetUrl = CreateTrustedAccountLink(
                    nameof(ResetPassword),
                    member.Id,
                    token);

                // ==========================================
                // SEND PASSWORD RESET EMAIL
                // ==========================================

                if (string.IsNullOrEmpty(resetUrl))
                {
                    _logger.LogError(
                        "Could not generate reset URL for member {MemberId}",
                        member.Id);
                }
                else
                {
                    try
                    {
                        var safeUrl =
                            System.Net.WebUtility.HtmlEncode(resetUrl);

                        var subject =
                            "Reset your password - Sengele Ministries";

                        var html = $@"
                            <div style='font-family:Arial,Helvetica,sans-serif;
                                        color:#222;
                                        line-height:1.6;
                                        max-width:650px;'>

                                <h2>SENGELE MINISTRIES</h2>

                                <p>Hello,</p>

                                <p>
                                    We received a request to reset
                                    your account password.
                                </p>

                                <p style='margin:30px 0;'>
                                    <a href='{safeUrl}'
                                       style='background:#111;
                                              color:#ffffff;
                                              padding:14px 24px;
                                              text-decoration:none;
                                              display:inline-block;
                                              font-weight:600;'>
                                        RESET MY PASSWORD
                                    </a>
                                </p>

                                <p>
                                    This link will expire in 30 minutes.
                                </p>

                                <p>
                                    If you did not request a password reset,
                                    you can safely ignore this email.
                                </p>

                            </div>";

                        await _emailSender.SendEmailAsync(
                            member.Email,
                            subject,
                            html);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(
                            ex,
                            "Error sending password reset email for member {MemberId}",
                            member.Id);
                    }
                }
            }

            // ==========================================
            // SAME RESPONSE FOR ALL EMAIL ADDRESSES
            // ==========================================

            TempData["SuccessMessage"] =
                "If an account exists with this email, " +
                "a password reset link will be sent.";

            return RedirectToAction("Login");
        }





        // ==========================================
        // RESET PASSWORD - GET
        // ==========================================

        [HttpGet]
        [AllowAnonymous]
        public async Task<IActionResult> ResetPassword(int memberId, string? token)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                return BadRequest("Invalid password reset link.");
            }

            var member = await _db.Members
                .FirstOrDefaultAsync(m => m.Id == memberId);

            if (member == null ||
                string.IsNullOrWhiteSpace(member.PasswordResetToken) ||
                member.PasswordResetTokenExpiresAt == null ||
                member.PasswordResetTokenExpiresAt <= DateTime.UtcNow)
            {
                return BadRequest("This password reset link is invalid or expired.");
            }

            var tokenHash = Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(token)));

            if (!string.Equals(member.PasswordResetToken, tokenHash,
                StringComparison.OrdinalIgnoreCase))
            {
                return BadRequest("This password reset link is invalid or expired.");
            }

            var model = new ResetPasswordViewModel
            {
                MemberId = member.Id,
                Token = token
            };

            return View(model);
        }

        // ==========================================
        // RESET PASSWORD - POST
        // ==========================================

        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResetPassword(
            ResetPasswordViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var member = await _db.Members
                .FirstOrDefaultAsync(m => m.Id == model.MemberId);

            if (member == null ||
                string.IsNullOrWhiteSpace(member.PasswordResetToken) ||
                member.PasswordResetTokenExpiresAt == null ||
                member.PasswordResetTokenExpiresAt <= DateTime.UtcNow ||
                string.IsNullOrWhiteSpace(model.Token))
            {
                ModelState.AddModelError(
                    string.Empty,
                    "This password reset link is invalid or expired.");

                return View(model);
            }

            // Verify the reset token
            var tokenHash = Convert.ToHexString(
                SHA256.HashData(
                    Encoding.UTF8.GetBytes(model.Token)));

            if (!string.Equals(
                member.PasswordResetToken,
                tokenHash,
                StringComparison.OrdinalIgnoreCase))
            {
                ModelState.AddModelError(
                    string.Empty,
                    "This password reset link is invalid or expired.");

                return View(model);
            }

            // Hash and save the new password
            var hasher =
                new Microsoft.AspNetCore.Identity.PasswordHasher<Member>();

            member.PasswordHash =
                hasher.HashPassword(member, model.NewPassword);

            // Make the reset link unusable
            member.PasswordResetToken = null;
            member.PasswordResetTokenExpiresAt = null;

            await _db.SaveChangesAsync();

            TempData["SuccessMessage"] =
                "Your password has been reset successfully. You can now sign in.";

            return RedirectToAction("Login");
        }



        // ==========================================
        // LOGIN - GET
        // ==========================================

        [HttpGet]
        public IActionResult Login()
        {
            return View();
        }


        // ==========================================
        // LOGIN - POST
        // ==========================================

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Login(
            LoginViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }


            var member = await _db.Members
                .FirstOrDefaultAsync(
                    m => m.Email == model.Email);


            if (member == null)
            {
                ModelState.AddModelError(
                    string.Empty,
                    "Invalid email or password.");

                return View(model);
            }


            var hasher =
                new Microsoft.AspNetCore.Identity
                    .PasswordHasher<Member>();


            // First try PasswordHasher verification
            var verify =
                hasher.VerifyHashedPassword(
                    member,
                    member.PasswordHash ?? string.Empty,
                    model.Password);


            if (verify ==
                Microsoft.AspNetCore.Identity
                    .PasswordVerificationResult.Failed)
            {
                // Support older SHA256 passwords
                var legacy =
                    HashPassword(model.Password);


                if (!string.Equals(
                    legacy,
                    member.PasswordHash,
                    StringComparison.OrdinalIgnoreCase))
                {
                    ModelState.AddModelError(
                        string.Empty,
                        "Invalid email or password.");

                    return View(model);
                }


                // Convert old password hash
                // to PasswordHasher
                member.PasswordHash =
                    hasher.HashPassword(
                        member,
                        model.Password);


                _db.Members.Update(member);

                await _db.SaveChangesAsync();
            }


            // ==========================================
            // CREATE CLAIMS
            // ==========================================

            var claims =
                new List<System.Security.Claims.Claim>
                {
                    new System.Security.Claims.Claim(
                        System.Security.Claims
                            .ClaimTypes.NameIdentifier,
                        member.Id.ToString()),

                    new System.Security.Claims.Claim(
                        System.Security.Claims
                            .ClaimTypes.Name,
                        member.FirstName + " " +
                        member.LastName),

                    new System.Security.Claims.Claim(
                        "MemberId",
                        member.Id.ToString())
                };


            // Add administrator claim when applicable
            if (member.IsAdmin)
            {
                claims.Add(
                    new System.Security.Claims.Claim(
                        "IsAdmin",
                        "true"));
            }


            var identity =
                new System.Security.Claims.ClaimsIdentity(
                    claims,
                    Microsoft.AspNetCore.Authentication.Cookies
                        .CookieAuthenticationDefaults
                        .AuthenticationScheme);


            var principal =
                new System.Security.Claims.ClaimsPrincipal(
                    identity);


            // ==========================================
            // PROTECT PUSH NOTIFICATIONS ON ACCOUNT SWITCH
            // ==========================================

            if (User.Identity?.IsAuthenticated == true &&
                int.TryParse(
                    User.FindFirst("MemberId")?.Value,
                    out int previousMemberId) &&
                previousMemberId > 0 &&
                previousMemberId != member.Id)
            {
                bool revoked = await RevokeCurrentPushDeviceAsync(
                    previousMemberId);

                if (!revoked)
                {
                    bool isFrench =
                        System.Globalization.CultureInfo.CurrentUICulture
                            .TwoLetterISOLanguageName == "fr";

                    ModelState.AddModelError(
                        string.Empty,
                        isFrench
                            ? "Impossible de sécuriser les notifications de cet appareil. Veuillez vous déconnecter puis réessayer."
                            : "Unable to secure notifications on this device. Please sign out and try again.");

                    return View(model);
                }
            }


            await HttpContext.SignInAsync(
                Microsoft.AspNetCore.Authentication.Cookies
                    .CookieAuthenticationDefaults
                    .AuthenticationScheme,
                principal);


            TempData["SuccessMessage"] =
                $"Welcome back, {member.FirstName}!";


            return RedirectToAction("Dashboard");
        }


        // ==========================================
        // LOGOUT
        // ==========================================

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Logout()
        {
            bool pushRevoked = true;

            // Revoke only the subscription of this authenticated member
            // on the browser or installed app initiating the logout.

            if (User.Identity?.IsAuthenticated == true &&
                int.TryParse(
                    User.FindFirst("MemberId")?.Value,
                    out int memberId) &&
                memberId > 0)
            {
                pushRevoked = await RevokeCurrentPushDeviceAsync(
                    memberId);
            }

            // Always sign out, even if notification revocation fails.

            await HttpContext.SignOutAsync(
                Microsoft.AspNetCore.Authentication.Cookies
                    .CookieAuthenticationDefaults
                    .AuthenticationScheme);

            if (!pushRevoked)
            {
                bool isFrench =
                    System.Globalization.CultureInfo.CurrentUICulture
                        .TwoLetterISOLanguageName == "fr";

                TempData["ErrorMessage"] = isFrench
                    ? "Vous êtes déconnecté, mais les notifications de cet appareil n'ont pas pu être désactivées. Veuillez les désactiver dans les réglages du navigateur ou de l'appareil."
                    : "You have signed out, but notifications on this device could not be disabled. Please disable them in your browser or device settings.";
            }

            return RedirectToAction(
                "Index",
                "Home");
        }


        // ==========================================
        // REVOKE PUSH NOTIFICATIONS ON THIS DEVICE
        // ==========================================

        private async Task<bool> RevokeCurrentPushDeviceAsync(
            int memberId)
        {
            if (!Request.Cookies.TryGetValue(
                    CommunityPushController.DeviceCookieName,
                    out string? deviceHash))
            {
                return true;
            }

            if (!CommunityPushController.IsValidDeviceHash(deviceHash))
            {
                DeletePushDeviceCookie();

                return true;
            }

            try
            {
                DateTime now = DateTime.UtcNow;

                // Use a short independent cancellation budget so logout
                // does not wait indefinitely for a database operation.

                using var timeout =
                    new System.Threading.CancellationTokenSource(
                        TimeSpan.FromSeconds(5));

                await _db.CommunityPushSubscriptions
                    .Where(s => s.MemberId == memberId &&
                                s.EndpointHash == deviceHash &&
                                s.IsEnabled)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(s => s.IsEnabled, false)
                        .SetProperty(s => s.UpdatedAtUtc, now),
                        timeout.Token);

                DeletePushDeviceCookie();

                return true;
            }
            catch (Exception ex)
            {
                // Retain the device cookie if revocation failed.
                // Never log the endpoint, device hash or encryption keys.

                _logger.LogWarning(
                    "Community push device revocation failed ({ErrorType}).",
                    ex.GetType().Name);

                return false;
            }
        }

        private void DeletePushDeviceCookie()
        {
            Response.Cookies.Delete(
                CommunityPushController.DeviceCookieName,
                new CookieOptions
                {
                    HttpOnly = true,
                    Secure = true,
                    SameSite = SameSiteMode.Lax,
                    Path = "/"
                });
        }


        // ==========================================
        // MEMBER DASHBOARD
        // ==========================================

        [HttpGet]
        [Authorize]
        public IActionResult Dashboard()
        {
            return View();
        }


        // ==========================================
        // MY PROFILE
        // ==========================================

        [HttpGet]
        [Authorize]
        public async Task<IActionResult> Profile()
        {
            var memberIdClaim =
                User.FindFirst("MemberId");


            if (memberIdClaim == null ||
                !int.TryParse(
                    memberIdClaim.Value,
                    out int memberId))
            {
                return RedirectToAction("Login");
            }


            var member = await _db.Members
                .FirstOrDefaultAsync(
                    m => m.Id == memberId);


            if (member == null)
            {
                return NotFound();
            }


            return View(member);
        }
        // ==========================================
        // UPDATE WEEKLY BLESSING PREFERENCES
        // ==========================================

        [HttpPost]
        [Authorize]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateWeeklyBlessingPreferences(
            [FromForm] bool weeklyBlessingSubscribed = false,
            [FromForm] string? weeklyBlessingLanguage = null)
        {
            bool isFrench =
                System.Globalization.CultureInfo.CurrentUICulture
                    .TwoLetterISOLanguageName == "fr";

            string T(string en, string fr) =>
                isFrench ? fr : en;

            var memberIdClaim = User.FindFirst("MemberId");

            if (memberIdClaim == null ||
                !int.TryParse(memberIdClaim.Value, out int memberId))
            {
                return RedirectToAction("Login");
            }

            var member = await _db.Members
                .FirstOrDefaultAsync(m => m.Id == memberId);

            if (member == null)
            {
                return NotFound();
            }

            // VALIDATE LANGUAGE

            string language =
                weeklyBlessingLanguage?.Trim().ToLowerInvariant()
                ?? (isFrench ? "fr" : "en");

            if (!ModelState.IsValid ||
                (language != "fr" && language != "en"))
            {
                TempData["ErrorMessage"] = T(
                    "Invalid subscription preferences.",
                    "Préférences d'abonnement invalides.");

                return RedirectToAction("Profile");
            }

            // EMAIL CONFIRMATION REQUIRED

            if (weeklyBlessingSubscribed && !member.EmailConfirmed)
            {
                TempData["ErrorMessage"] = T(
                    "Please confirm your email address first.",
                    "Veuillez d'abord confirmer votre adresse email.");

                return RedirectToAction("Profile");
            }

            // SUBSCRIPTION

            if (weeklyBlessingSubscribed)
            {
                if (!member.WeeklyBlessingSubscribed)
                {
                    member.WeeklyBlessingSubscribedAtUtc =
                        DateTime.UtcNow;

                    member.WeeklyBlessingUnsubscribeTokenHash = null;
                }

                member.WeeklyBlessingSubscribed = true;
            }
            else
            {
                // UNSUBSCRIBE

                member.WeeklyBlessingSubscribed = false;
                member.WeeklyBlessingSubscribedAtUtc = null;
                member.WeeklyBlessingUnsubscribeTokenHash = null;
            }

            member.WeeklyBlessingLanguage = language;

            await _db.SaveChangesAsync();

            TempData["SuccessMessage"] = T(
                "Your weekly blessing preferences have been saved.",
                "Vos préférences de la Bénédiction de la semaine ont été enregistrées.");

            return RedirectToAction("Profile");
        }

        // ==========================================
        // EDIT PROFILE - GET
        // ==========================================

        [HttpGet]
        [Authorize]
        public async Task<IActionResult> EditProfile()
        {
            var memberIdClaim =
                User.FindFirst("MemberId");


            if (memberIdClaim == null ||
                !int.TryParse(
                    memberIdClaim.Value,
                    out int memberId))
            {
                return RedirectToAction("Login");
            }


            var member = await _db.Members
                .FirstOrDefaultAsync(
                    m => m.Id == memberId);


            if (member == null)
            {
                return NotFound();
            }


            return View(member);
        }


        // ==========================================
        // EDIT PROFILE - POST
        // ==========================================

        [HttpPost]
        [Authorize]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditProfile(
            Member model,
            IFormFile? profileImage)
        {
            var memberIdClaim =
                User.FindFirst("MemberId");


            if (memberIdClaim == null ||
                !int.TryParse(
                    memberIdClaim.Value,
                    out int memberId))
            {
                return RedirectToAction("Login");
            }


            var member = await _db.Members
                .FirstOrDefaultAsync(
                    m => m.Id == memberId);


            if (member == null)
            {
                return NotFound();
            }


            // ==========================================
            // UPDATE PERSONAL INFORMATION
            // ==========================================

            // Validate a changed email before saving profile updates.
            string newEmail = model.Email?.Trim() ?? string.Empty;

            if (string.IsNullOrWhiteSpace(newEmail) ||
                !new System.ComponentModel.DataAnnotations.EmailAddressAttribute()
                    .IsValid(newEmail))
            {
                ModelState.AddModelError(
                    "Email",
                    "Invalid email address / Adresse email invalide.");

                return View(member);
            }

            bool emailChanged = !string.Equals(
                member.Email,
                newEmail,
                StringComparison.Ordinal);

            if (emailChanged)
            {
                bool emailExists = await _db.Members.AnyAsync(
                    m => m.Id != member.Id &&
                         m.Email == newEmail);

                if (emailExists)
                {
                    ModelState.AddModelError(
                        "Email",
                        "This email address is already in use. / Cette adresse email est déjà utilisée.");

                    return View(member);
                }

                // Keep subscription preferences, but require confirmation
                // of the new recipient address before any weekly email.
                member.Email = newEmail;
                member.EmailConfirmed = false;
                member.EmailConfirmationToken = null;
                member.EmailConfirmationTokenExpiresAt = null;

                member.PasswordResetToken = null;
                member.PasswordResetTokenExpiresAt = null;
                member.WeeklyBlessingUnsubscribeTokenHash = null;
            }

            member.FirstName = model.FirstName;
            member.LastName = model.LastName;
            member.Phone = model.Phone;
            member.DateOfBirth = model.DateOfBirth;
            member.StreetAddress = model.StreetAddress;
            member.City = model.City;
            member.State = model.State;
            member.ZipCode = model.ZipCode;
            member.Country = model.Country;


            // ==========================================
            // PROFILE PICTURE
            // ==========================================

            if (profileImage != null &&
                profileImage.Length > 0)
            {
                const long maxImageSize = 5 * 1024 * 1024;

                var allowedExtensions =
                    new[]
                    {
                        ".jpg",
                        ".jpeg",
                        ".png",
                        ".webp"
                    };

                var allowedContentTypes =
                    new[]
                    {
                        "image/jpeg",
                        "image/png",
                        "image/webp"
                    };

                if (profileImage.Length > maxImageSize)
                {
                    ModelState.AddModelError(
                        string.Empty,
                        "Please choose an image smaller than 5 MB / Veuillez choisir une image de moins de 5 Mo.");

                    return View(member);
                }


                var extension =
                    Path.GetExtension(
                        profileImage.FileName)
                        .ToLowerInvariant();


                if (!allowedExtensions.Contains(
                    extension))
                {
                    ModelState.AddModelError(
                        string.Empty,
                        "Please choose a JPG, PNG or WebP image. / Veuillez choisir une image JPG, PNG ou WebP.");

                    return View(member);
                }

                if (!allowedContentTypes.Contains(
                    profileImage.ContentType,
                    StringComparer.OrdinalIgnoreCase))
                {
                    ModelState.AddModelError(
                        string.Empty,
                        "The uploaded file type is not supported. / Le type de fichier téléchargé n'est pas pris en charge.");

                    return View(member);
                }

                if (!await HasValidImageSignatureAsync(
                    profileImage,
                    extension,
                    HttpContext.RequestAborted))
                {
                    ModelState.AddModelError(
                        string.Empty,
                        "The uploaded file is not a valid image. / Le fichier téléchargé n'est pas une image valide.");

                    return View(member);
                }

                var imageUrl = await _profileImageStorage.UploadAsync(
                    member.Id,
                    profileImage,
                    extension,
                    HttpContext.RequestAborted);

                member.ProfileImageUrl =
                    $"{imageUrl}{(imageUrl.Contains('?') ? '&' : '?')}v={DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}";
            }


            // ==========================================
            // SAVE PROFILE CHANGES
            // ==========================================

            await _db.SaveChangesAsync();

            if (emailChanged)
            {
                TempData["SuccessMessage"] =
                    "Please confirm your new email address. / " +
                    "Veuillez confirmer votre nouvelle adresse email.";

                return RedirectToAction("ResendConfirmation");
            }


            TempData["SuccessMessage"] =
                System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fr"
                    ? "Votre profil a été mis à jour avec succès."
                    : "Your profile was updated successfully.";


            return RedirectToAction("Profile");
        }

        private static async Task<bool> HasValidImageSignatureAsync(
            IFormFile image,
            string extension,
            CancellationToken cancellationToken)
        {
            await using var stream = image.OpenReadStream();
            var header = new byte[12];
            var bytesRead = await stream.ReadAsync(
                header.AsMemory(0, header.Length),
                cancellationToken);

            if (extension is ".jpg" or ".jpeg")
            {
                return bytesRead >= 3 &&
                    header[0] == 0xFF &&
                    header[1] == 0xD8 &&
                    header[2] == 0xFF;
            }

            if (extension == ".png")
            {
                return bytesRead >= 8 &&
                    header[0] == 0x89 &&
                    header[1] == 0x50 &&
                    header[2] == 0x4E &&
                    header[3] == 0x47 &&
                    header[4] == 0x0D &&
                    header[5] == 0x0A &&
                    header[6] == 0x1A &&
                    header[7] == 0x0A;
            }

            return extension == ".webp" &&
                bytesRead >= 12 &&
                header[0] == (byte)'R' &&
                header[1] == (byte)'I' &&
                header[2] == (byte)'F' &&
                header[3] == (byte)'F' &&
                header[8] == (byte)'W' &&
                header[9] == (byte)'E' &&
                header[10] == (byte)'B' &&
                header[11] == (byte)'P';
        }


        // ==========================================
        // MY ORDERS
        // ==========================================

        [HttpGet]
        [Authorize]
        public async Task<IActionResult> Orders()
        {
            var memberIdClaim =
                User.FindFirst("MemberId");


            if (memberIdClaim == null ||
                !int.TryParse(
                    memberIdClaim.Value,
                    out int memberId))
            {
                return RedirectToAction("Login");
            }


            var orders =
                await _db.Orders
                    .Where(
                        o => o.MemberId == memberId)
                    .OrderByDescending(
                        o => o.CreatedAt)
                    .ToListAsync();


            return View(orders);
        }


        // ==========================================
        // ORDER DETAILS
        // ==========================================

        [HttpGet]
        [Authorize]
        public async Task<IActionResult> OrderDetails(
            int id)
        {
            var memberIdClaim =
                User.FindFirst("MemberId");


            if (memberIdClaim == null ||
                !int.TryParse(
                    memberIdClaim.Value,
                    out int memberId))
            {
                return RedirectToAction("Login");
            }


            var order =
                await _db.Orders
                    .Include(
                        o => o.OrderItems)
                    .FirstOrDefaultAsync(
                        o =>
                            o.OrderId == id &&
                            o.MemberId == memberId);


            if (order == null)
            {
                return NotFound();
            }


            return View(order);
        }


        // ==========================================
        // LEGACY PASSWORD SUPPORT
        // ==========================================

        private static string HashPassword(
            string password)
        {
            using var sha =
                SHA256.Create();


            var bytes =
                Encoding.UTF8.GetBytes(
                    password ?? string.Empty);


            var hash =
                sha.ComputeHash(bytes);


            return Convert.ToHexString(hash);
        }
    }
}