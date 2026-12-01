using Microsoft.AspNetCore.Identity;

public class AppUser : IdentityUser
{
        public int PlayerId { get; set; }
    //will add extra properties if needed
}
