using System;
using System.ComponentModel.DataAnnotations;

namespace SageTIMSIntegration.API.Models.Auth
{
    public class LoginRequestDto
    {
        [Required]
        public string Username { get; set; }
        
        [Required]
        public string Password { get; set; }
    }

    public class LoginResponseDto
    {
        public string Username { get; set; }
        
        public string Token { get; set; }
        
        public string Role { get; set; }
        
        public DateTime Expires { get; set; }
    }

    public class TokenValidationDto
    {
        public bool IsValid { get; set; }
        
        public string Username { get; set; }
        
        public string Role { get; set; }
    }

    public class UserDto
    {
        public int Id { get; set; }
        
        [Required]
        public string Username { get; set; }
        
        public string Password { get; set; }
        
        [Required]
        public string Role { get; set; }
        
        public string EmailAddress { get; set; }
        
        public bool IsActive { get; set; } = true;
        
        public DateTime? LastLogin { get; set; }
    }
}