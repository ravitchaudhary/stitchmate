using Microsoft.Extensions.Logging;
using Microsoft.EntityFrameworkCore;
using StitchMate.Application.Common;
using StitchMate.Domain.Common;
using StitchMate.Domain.Entities;

namespace StitchMate.Application.Features;

public record RegisterRequest(string FullName, string Email, string Phone, string Password, Gender? Gender);
public record LoginRequest(string Email, string Password);
public record RefreshRequest(string RefreshToken);
public record UserDto(Guid Id, string FullName, string Email, string Phone, string Role, List<string>? Permissions = null, bool EmailVerified = true);
public record CodeRequest(string Code);
public record ForgotPasswordRequest(string Email);
public record VerifyResetCodeRequest(string Email, string Code);
public record ResetPasswordWithCodeRequest(string Email, string Code, string NewPassword);
public record AuthResponse(string AccessToken, string RefreshToken, DateTime ExpiresInUtc, UserDto User);

public class AuthService(IAppDbContext db, ITokenService tokens, IPasswordHasher hasher, IPermissionService perms, IEmailSender email, ICurrentUser currentUser, ILogger<AuthService> log)
{
    /// <param name="staffOnly">null = any, true = staff apps only, false = customer app only (separate auth per FR-01).</param>
    public async Task<AuthResponse> RegisterCustomerAsync(RegisterRequest r, CancellationToken ct)
    {
        var email = r.Email.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(r.FullName) || string.IsNullOrWhiteSpace(email))
            throw new AppException("Name and email are required.");
        if (r.Password is null || r.Password.Length < 8)
            throw new AppException("Password must be at least 8 characters.");
        if (await db.Users.AnyAsync(u => u.Email == email, ct))
            throw AppException.Conflict("An account with this email already exists.");

        var user = new AppUser
        {
            FullName = r.FullName.Trim(), Email = email, Phone = r.Phone.Trim(),
            PasswordHash = hasher.Hash(r.Password), Role = UserRole.Customer,
            CustomerProfile = new CustomerProfile { Gender = r.Gender }
        };
        user.CustomerProfile.MeasurementProfiles.Add(new MeasurementProfile { Name = "Self", Gender = r.Gender ?? Gender.Male });
        db.Users.Add(user);
        await db.SaveChangesAsync(ct);
        // The account is usable straight away; the address is confirmed with the code we mail now (orders need it).
        try { await SendCodeAsync(user, VerifyPurpose, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Verification email could not be sent to the new customer {UserId}", user.Id); }
        return await IssueAsync(user, ct);
    }

    public async Task<AuthResponse> LoginAsync(LoginRequest r, bool? staffOnly, CancellationToken ct)
    {
        var email = r.Email.Trim().ToLowerInvariant();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == email, ct);
        // The caller always sees the same message (no hint which part was wrong); the audit log records the real reason.
        async Task<AppException> Fail(string reason)
        {
            db.AuditLogs.Add(new AuditLog { UserId = user?.Id, UserRole = user?.Role.ToString(), Action = "LoginFailed", EntityName = nameof(AppUser), EntityId = user?.Id.ToString(), NewValues = System.Text.Json.JsonSerializer.Serialize(new { email = email.Length > 120 ? email[..120] : email }), Reason = reason });
            await db.SaveChangesAsync(ct);
            return new AppException("Invalid email or password.", 401);
        }
        if (user is null) throw await Fail("Unknown email");
        if (!user.IsActive) throw await Fail("Account disabled");
        if (!hasher.Verify(r.Password, user.PasswordHash)) throw await Fail("Wrong password");
        var isStaff = user.Role != UserRole.Customer;
        if (staffOnly == true && !isStaff || staffOnly == false && isStaff) throw await Fail(isStaff ? "Staff account used the customer app" : "Customer account used a staff app");
        user.LastLoginUtc = DateTime.UtcNow;
        db.AuditLogs.Add(new AuditLog { UserId = user.Id, UserRole = user.Role.ToString(), Action = "LoginSucceeded", EntityName = nameof(AppUser), EntityId = user.Id.ToString() });
        return await IssueAsync(user, ct);
    }

    public async Task<AuthResponse> RefreshAsync(string refreshToken, CancellationToken ct)
    {
        var hash = tokens.Hash(refreshToken);
        var existing = await db.RefreshTokens.Include(t => t.User).FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (existing is null) throw new AppException("Invalid refresh token.", 401);
        if (existing.RevokedAtUtc != null)
        {
            // Reuse of a rotated token: revoke the whole family for this user.
            var all = await db.RefreshTokens.Where(t => t.UserId == existing.UserId && t.RevokedAtUtc == null).ToListAsync(ct);
            all.ForEach(t => t.RevokedAtUtc = DateTime.UtcNow);
            db.AuditLogs.Add(new AuditLog { UserId = existing.UserId, UserRole = existing.User?.Role.ToString(), Action = "RefreshTokenReuse", EntityName = nameof(AppUser), EntityId = existing.UserId.ToString(), Reason = "A refresh token that had already been used was presented. All of this user's sessions were signed out (possible token theft)." });
            await db.SaveChangesAsync(ct);
            throw new AppException("Refresh token has been revoked.", 401);
        }
        if (!existing.IsActive || existing.User is null || !existing.User.IsActive)
            throw new AppException("Refresh token expired.", 401);

        var response = await IssueAsync(existing.User, ct, saveAfter: false);
        existing.RevokedAtUtc = DateTime.UtcNow;
        existing.ReplacedByTokenHash = tokens.Hash(response.RefreshToken);
        await db.SaveChangesAsync(ct);
        return response;
    }

    public async Task LogoutAsync(string refreshToken, CancellationToken ct)
    {
        var hash = tokens.Hash(refreshToken);
        var t = await db.RefreshTokens.FirstOrDefaultAsync(x => x.TokenHash == hash, ct);
        if (t is { RevokedAtUtc: null })
        {
            t.RevokedAtUtc = DateTime.UtcNow;
            db.AuditLogs.Add(new AuditLog { UserId = t.UserId, Action = "Logout", EntityName = nameof(AppUser), EntityId = t.UserId.ToString() });
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task RevokeAllForUserAsync(Guid userId, CancellationToken ct)
    {
        var all = await db.RefreshTokens.Where(t => t.UserId == userId && t.RevokedAtUtc == null).ToListAsync(ct);
        all.ForEach(t => t.RevokedAtUtc = DateTime.UtcNow);
        await db.SaveChangesAsync(ct);
    }

    private async Task<AuthResponse> IssueAsync(AppUser user, CancellationToken ct, bool saveAfter = true)
    {
        var (token, hash) = tokens.CreateRefreshToken();
        db.RefreshTokens.Add(new RefreshToken { UserId = user.Id, TokenHash = hash, ExpiresAtUtc = DateTime.UtcNow.AddDays(14) });
        if (saveAfter) await db.SaveChangesAsync(ct);
        return new AuthResponse(tokens.CreateAccessToken(user), token, DateTime.UtcNow.AddMinutes(30),
            new UserDto(user.Id, user.FullName, user.Email, user.Phone, user.Role.ToString(), user.Role == UserRole.Customer ? null : (await perms.ForRoleAsync(user.Role, ct)).OrderBy(x => x).ToList(), user.EmailVerified || !await email.RequireVerifiedAsync(ct)));
    }

    // ---------------------------------------------------------------- email codes (verification and forgotten password)
    private const string VerifyPurpose = "VerifyEmail", ResetPurpose = "ResetPassword";
    private const int CodeMinutes = 10, MaxAttempts = 5, ResendSeconds = 60, MaxPerHour = 5;

    /// <summary>Mails a fresh 6-digit code and cancels the older ones. Asking again too soon, or too often, is refused.</summary>
    private async Task SendCodeAsync(AppUser user, string purpose, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var recent = await db.EmailOtps.Where(o => o.UserId == user.Id && o.Purpose == purpose && o.CreatedAtUtc > now.AddHours(-1)).OrderByDescending(o => o.CreatedAtUtc).ToListAsync(ct);
        if (recent.Count >= MaxPerHour) throw new AppException("Too many codes were requested. Please try again in an hour.", 429);
        if (recent.Count > 0 && (now - recent[0].CreatedAtUtc).TotalSeconds < ResendSeconds) throw new AppException("Please wait a minute before asking for another code.", 429);
        foreach (var o in await db.EmailOtps.Where(o => o.UserId == user.Id && o.Purpose == purpose && o.UsedAtUtc == null).ToListAsync(ct)) o.UsedAtUtc = now;
        var code = System.Security.Cryptography.RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
        var otp = new EmailOtp { UserId = user.Id, Purpose = purpose, ExpiresAtUtc = now.AddMinutes(CodeMinutes) };
        otp.CodeHash = tokens.Hash($"{otp.Id}:{code}");
        db.EmailOtps.Add(otp);
        await db.SaveChangesAsync(ct);
        var (subject, intro) = purpose == VerifyPurpose
            ? ("Verify your StitchMate email", "Use this code to verify your email address.")
            : ("Reset your StitchMate password", "Use this code to reset your password.");
        var body = $"<div style=\"font-family:Arial,sans-serif;max-width:420px\"><h2 style=\"color:#14233f\">StitchMate</h2><p>Hi {System.Net.WebUtility.HtmlEncode(user.FullName)},</p><p>{intro}</p>" +
                   $"<p style=\"font-size:32px;font-weight:bold;letter-spacing:8px;color:#14233f\">{code}</p><p>The code works for {CodeMinutes} minutes. Never share it with anyone. If you did not ask for it, you can ignore this email.</p></div>";
        try { await email.SendAsync(user.Email, subject, body, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Sending the {Purpose} email failed", purpose);
            throw new AppException("We could not send the email right now. Please try again in a little while.", 502);
        }
    }

    /// <summary>Checks a code against the newest unused one for the user. A wrong guess counts; five wrong guesses cancel the code.</summary>
    private async Task CheckCodeAsync(AppUser user, string purpose, string? code, bool consume, CancellationToken ct)
    {
        var otp = await db.EmailOtps.Where(o => o.UserId == user.Id && o.Purpose == purpose && o.UsedAtUtc == null).OrderByDescending(o => o.CreatedAtUtc).FirstOrDefaultAsync(ct);
        if (otp is null || otp.ExpiresAtUtc < DateTime.UtcNow || otp.Attempts >= MaxAttempts) throw new AppException("This code has expired. Please ask for a new one.", 400, "OTP_EXPIRED");
        if (string.IsNullOrWhiteSpace(code) || tokens.Hash($"{otp.Id}:{code.Trim()}") != otp.CodeHash)
        {
            otp.Attempts++;
            await db.SaveChangesAsync(ct);
            throw new AppException("That code is not correct.", 400, "OTP_INVALID");
        }
        if (consume) otp.UsedAtUtc = DateTime.UtcNow;
    }

    private async Task<AppUser> MeAsync(CancellationToken ct)
    {
        var uid = currentUser.RequireUserId();
        return await db.Users.FirstOrDefaultAsync(u => u.Id == uid && u.IsActive, ct) ?? throw new AppException("Please sign in again.", 401);
    }

    public async Task SendVerificationCodeAsync(CancellationToken ct)
    {
        var u = await MeAsync(ct);
        if (u.EmailVerified) throw new AppException("Your email is already verified.", 409);
        await SendCodeAsync(u, VerifyPurpose, ct);
    }

    public async Task VerifyEmailAsync(string? code, CancellationToken ct)
    {
        var u = await MeAsync(ct);
        if (u.EmailVerified) return;
        await CheckCodeAsync(u, VerifyPurpose, code, true, ct);
        u.EmailVerified = true;
        db.AuditLogs.Add(new AuditLog { UserId = u.Id, UserRole = u.Role.ToString(), Action = "EmailVerified", EntityName = nameof(AppUser), EntityId = u.Id.ToString() });
        await db.SaveChangesAsync(ct);
    }

    private async Task<AppUser?> CustomerByEmailAsync(string? email, CancellationToken ct)
    {
        var e = (email ?? "").Trim().ToLowerInvariant();
        return e.Length == 0 ? null : await db.Users.FirstOrDefaultAsync(u => u.Email == e && u.Role == UserRole.Customer && u.IsActive, ct);
    }

    /// <summary>Always answers the same way, so the screen cannot be used to find out which emails have accounts.</summary>
    public async Task ForgotPasswordAsync(string? address, CancellationToken ct)
    {
        // Checked before looking the account up, so the answer does not reveal which emails have accounts.
        if (!await email.IsReadyAsync(ct)) throw new AppException("Password reset by email is not available right now. Please contact the shop.", 503);
        var u = await CustomerByEmailAsync(address, ct);
        if (u is null) return;
        try { await SendCodeAsync(u, ResetPurpose, ct); }
        catch (AppException ex) when (ex.StatusCode is 429 or 502) { log.LogWarning("Password reset code for {UserId} not sent: {Reason}", u.Id, ex.Message); }
    }

    public async Task VerifyResetCodeAsync(VerifyResetCodeRequest r, CancellationToken ct)
    {
        var u = await CustomerByEmailAsync(r.Email, ct) ?? throw new AppException("This code has expired. Please ask for a new one.", 400, "OTP_EXPIRED");
        await CheckCodeAsync(u, ResetPurpose, r.Code, false, ct);
    }

    public async Task ResetPasswordAsync(ResetPasswordWithCodeRequest r, CancellationToken ct)
    {
        if (r.NewPassword is null || r.NewPassword.Length < 8) throw new AppException("Password must be at least 8 characters.");
        var u = await CustomerByEmailAsync(r.Email, ct) ?? throw new AppException("This code has expired. Please ask for a new one.", 400, "OTP_EXPIRED");
        await CheckCodeAsync(u, ResetPurpose, r.Code, true, ct);
        u.PasswordHash = hasher.Hash(r.NewPassword);
        u.EmailVerified = true; // they received the code at this address
        foreach (var t in await db.RefreshTokens.Where(t => t.UserId == u.Id && t.RevokedAtUtc == null).ToListAsync(ct)) t.RevokedAtUtc = DateTime.UtcNow;
        db.AuditLogs.Add(new AuditLog { UserId = u.Id, UserRole = u.Role.ToString(), Action = "PasswordReset", EntityName = nameof(AppUser), EntityId = u.Id.ToString(), Reason = "Forgotten password, reset with an emailed code. All sessions were signed out." });
        await db.SaveChangesAsync(ct);
    }
}
