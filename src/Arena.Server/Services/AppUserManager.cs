using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

public sealed class AppUserManager(
        IUserStore<AppUser> store,
        IOptions<IdentityOptions> optionsAccessor,
        IPasswordHasher<AppUser> passwordHasher,
        IEnumerable<IUserValidator<AppUser>> userValidators,
        IEnumerable<IPasswordValidator<AppUser>> passwordValidators,
        ILookupNormalizer keyNormalizer,
        IdentityErrorDescriber errors,
        IServiceProvider services,
        ILogger<UserManager<AppUser>> logger,
        AppDbContext db)
        : UserManager<AppUser>(
            store, optionsAccessor, passwordHasher, userValidators,
            passwordValidators, keyNormalizer, errors, services, logger)
    {
        // Prevents two concurrent /register requests from picking the same PlayerId
        private static readonly SemaphoreSlim PlayerIdLock = new(1, 1);

        public override async Task<IdentityResult> CreateAsync(AppUser user)
        {
            if (user.PlayerId > 0)
            {
                return await base.CreateAsync(user);
            }

            await PlayerIdLock.WaitAsync();
            try
            {
                var maxId = await db.Users.MaxAsync(u => (int?)u.PlayerId) ?? 0;
                user.PlayerId = maxId + 1;
                return await base.CreateAsync(user);
            }
            finally
            {
                PlayerIdLock.Release();
            }
        }
    }