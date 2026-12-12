using System.Data;
using System.Security.Claims;
using CodeVerseTrade.Application.Abstractions;
using CodeVerseTrade.Domain.Common;
using CodeVerseTrade.Domain.Enums;
using CodeVerseTrade.Infrastructure.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace CodeVerseTrade.Infrastructure.Identity;

public sealed class IdentityAuthService(
    UserManager<ApplicationUser> userManager,
    SignInManager<ApplicationUser> signInManager,
    AppDbContext db,
    IHttpContextAccessor httpContextAccessor,
    ICurrentUser currentUser,
    ILogger<IdentityAuthService> logger) : IAuthService
{
    public async Task<Result<AuthUserDto>> LoginAsync(string email, string password, CancellationToken ct = default)
    {
        var normalizedEmail = email.Trim();
        var user = await userManager.FindByEmailAsync(normalizedEmail);
        if (user is null || !user.IsActive)
        {
            logger.LogWarning("SecurityEvent=LoginFailed Reason={Reason} Email={Email}",
                user is null ? "UnknownAccount" : "InactiveUser", normalizedEmail);
            return Result<AuthUserDto>.Unauthorized("البريد الإلكتروني أو كلمة المرور غير صحيحة.");
        }

        var tenant = await db.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == user.TenantId, ct);

        if (tenant is null || !tenant.IsActive)
        {
            logger.LogWarning("SecurityEvent=LoginBlocked Reason=TenantSuspended UserId={UserId} TenantId={TenantId}",
                user.Id, user.TenantId);
            return Result<AuthUserDto>.Forbidden("حساب الشركة معلق حالياً.");
        }

        var passwordCheck = await signInManager.CheckPasswordSignInAsync(user, password, lockoutOnFailure: true);
        if (passwordCheck.IsLockedOut)
        {
            logger.LogWarning("SecurityEvent=AccountLockedOut UserId={UserId} TenantId={TenantId}",
                user.Id, user.TenantId);
            return Result<AuthUserDto>.Forbidden("تم تعليق الحساب مؤقتاً بسبب تكرار محاولات الدخول الخاطئة.");
        }
        if (!passwordCheck.Succeeded)
        {
            logger.LogWarning("SecurityEvent=LoginFailed Reason=InvalidPassword UserId={UserId} TenantId={TenantId}",
                user.Id, user.TenantId);
            return Result<AuthUserDto>.Unauthorized("البريد الإلكتروني أو كلمة المرور غير صحيحة.");
        }

        var roles = await userManager.GetRolesAsync(user);
        var role = roles.FirstOrDefault() ?? TradeRoles.SalesClerk;

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Email, user.Email ?? string.Empty),
            new(ClaimTypes.Role, role),
            new(TradeClaimTypes.TenantId, user.TenantId.ToString()),
            new(TradeClaimTypes.FullName, user.FullName),
            new(TradeClaimTypes.TenantActive, "true"),
            new("AspNet.Identity.SecurityStamp", user.SecurityStamp ?? string.Empty)
        };

        var identity = new ClaimsIdentity(claims, IdentityConstants.ApplicationScheme);
        var principal = new ClaimsPrincipal(identity);

        await httpContextAccessor.HttpContext!.SignInAsync(
            IdentityConstants.ApplicationScheme,
            principal,
            new AuthenticationProperties
            {
                IsPersistent = true,
                AllowRefresh = true
            });

        // Bind principal on current HttpContext so GetAndStoreTokens binds CSRF to the authenticated user
        httpContextAccessor.HttpContext!.User = principal;

        return Result<AuthUserDto>.Success(new AuthUserDto(
            user.Id,
            user.TenantId,
            user.Email ?? string.Empty,
            user.FullName,
            role));
    }

    public async Task<Result> LogoutAsync(CancellationToken ct = default)
    {
        if (currentUser.IsAuthenticated && currentUser.UserId != Guid.Empty)
        {
            var user = await userManager.FindByIdAsync(currentUser.UserId.ToString());
            if (user is not null)
            {
                await userManager.UpdateSecurityStampAsync(user);
                logger.LogInformation("SecurityEvent=UserLoggedOut UserId={UserId} TenantId={TenantId}",
                    user.Id, user.TenantId);
            }
        }

        if (httpContextAccessor.HttpContext is not null)
            await httpContextAccessor.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);

        return Result.Success();
    }

    public async Task<Result<AuthUserDto>> GetCurrentUserAsync(CancellationToken ct = default)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId == Guid.Empty)
            return Result<AuthUserDto>.Unauthorized("يرجى تسجيل الدخول للمتابعة.");

        var user = await db.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == currentUser.UserId, ct);

        if (user is null || !user.IsActive)
            return Result<AuthUserDto>.Unauthorized("انتهت صلاحية الجلسة أو تم تعطيل الحساب.");

        return Result<AuthUserDto>.Success(new AuthUserDto(
            user.Id,
            user.TenantId,
            user.Email ?? string.Empty,
            user.FullName,
            currentUser.Role));
    }

    /// <summary>
    /// Deactivates a user while atomically preventing deactivation of the last active Owner in a tenant.
    /// Uses a tenant-scoped exclusive SQL Server sp_getapplock inside a ReadCommitted transaction
    /// to serialize concurrent owner deactivations without Serializable range-lock deadlocks.
    /// </summary>
    public async Task<Result> DeactivateUserAsync(Guid tenantId, Guid targetUserId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, ct);

        var lockResource = $"tradecore:owner-guard:{tenantId:N}";
        int lockResult;
        await using (var cmd = db.Database.GetDbConnection().CreateCommand())
        {
            cmd.Transaction = tx.GetDbTransaction();
            cmd.CommandText = "sp_getapplock";
            cmd.CommandType = CommandType.StoredProcedure;
            cmd.Parameters.Add(new SqlParameter("@Resource", SqlDbType.NVarChar, 255) { Value = lockResource });
            cmd.Parameters.Add(new SqlParameter("@LockMode", SqlDbType.VarChar, 32) { Value = "Exclusive" });
            cmd.Parameters.Add(new SqlParameter("@LockOwner", SqlDbType.VarChar, 32) { Value = "Transaction" });
            cmd.Parameters.Add(new SqlParameter("@LockTimeout", SqlDbType.Int) { Value = 5000 });
            var returnParam = new SqlParameter("@RETURN_VALUE", SqlDbType.Int) { Direction = ParameterDirection.ReturnValue };
            cmd.Parameters.Add(returnParam);
            await cmd.ExecuteNonQueryAsync(ct);
            lockResult = returnParam.Value is int v ? v : -999;
        }

        if (lockResult < 0)
        {
            await tx.RollbackAsync(ct);
            return Result.Conflict("تعذر الحصول على قفل الأمان للمالك. يرجى إعادة المحاولة.");
        }

        var target = await db.Users.FirstOrDefaultAsync(u => u.Id == targetUserId && u.TenantId == tenantId, ct);
        if (target is null)
            return Result.NotFound("المستخدم غير موجود.");

        var roles = await userManager.GetRolesAsync(target);
        if (roles.Contains(TradeRoles.Owner))
        {
            var ownerRoleId = await db.Roles
                .Where(r => r.Name == TradeRoles.Owner)
                .Select(r => r.Id)
                .FirstOrDefaultAsync(ct);

            var activeOwnerCount = await db.Users
                .Where(u => u.TenantId == tenantId && u.IsActive)
                .Join(db.UserRoles.Where(ur => ur.RoleId == ownerRoleId),
                    u => u.Id,
                    ur => ur.UserId,
                    (u, _) => u.Id)
                .CountAsync(ct);

            if (activeOwnerCount <= 1)
            {
                logger.LogWarning("SecurityEvent=LastOwnerDeactivationBlocked TargetUserId={TargetUserId} TenantId={TenantId}",
                    targetUserId, tenantId);
                return Result.Conflict("لا يمكن تعطيل آخر مالك نشط في الشركة.");
            }
        }

        target.IsActive = false;
        await userManager.UpdateSecurityStampAsync(target);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        logger.LogInformation("SecurityEvent=UserDeactivated TargetUserId={TargetUserId} TenantId={TenantId} ActorUserId={ActorUserId}",
            targetUserId, tenantId, currentUser.UserId);
        return Result.Success();
    }
}
