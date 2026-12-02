using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using SageTIMSIntegration.Infrastructure.Security;
using System.ComponentModel.DataAnnotations;

namespace SageTIMSIntegration.API.Controllers
{
    [ApiController]
    [Route("api/v1/auth")]
    public class AuthController : ControllerBase
    {
        private readonly ILogger<AuthController> _logger;
        private readonly AuthenticationService _authService;

        public AuthController(
            ILogger<AuthController> logger,
            AuthenticationService authService)
        {
            _logger = logger;
            _authService = authService;
        }

        [HttpPost("login")]
        [AllowAnonymous]
        public async Task<IActionResult> Login([FromBody] LoginRequest request)
        {
            try
            {
                if (string.IsNullOrEmpty(request.Username) || string.IsNullOrEmpty(request.Password))
                {
                    return BadRequest("Username and password are required");
                }

                var (success, token, role, username) = await _authService.AuthenticateUser(request.Username, request.Password);
                
                if (!success)
                {
                    return Unauthorized("Invalid username or password");
                }

                return Ok(new LoginResponse
                {
                    Username = username,
                    Token = token,
                    Role = role,
                    Expires = DateTime.UtcNow.AddHours(1) // Token expiration
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error during login for user {Username}", request.Username);
                return StatusCode(500, "An error occurred during login");
            }
        }

        [HttpPost("register")]
        [Authorize(Roles = "Administrator")]
        public async Task<IActionResult> Register([FromBody] RegisterRequest request)
        {
            try
            {
                if (string.IsNullOrEmpty(request.Username) || 
                    string.IsNullOrEmpty(request.Password) || 
                    string.IsNullOrEmpty(request.Role))
                {
                    return BadRequest("Username, password, and role are required");
                }

                var success = await _authService.CreateUser(
                    request.Username, 
                    request.Password, 
                    request.Email, 
                    request.Role);
                
                if (!success)
                {
                    return BadRequest("User creation failed. The username may already exist or the role is invalid.");
                }

                return Ok(new { message = "User created successfully" });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error during user registration for {Username}", request.Username);
                return StatusCode(500, "An error occurred during user registration");
            }
        }

        [HttpGet("users")]
        [Authorize(Roles = "Administrator")]
        public async Task<IActionResult> GetAllUsers()
        {
            try
            {
                var users = await _authService.GetAllUsers();
                return Ok(users);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error retrieving users");
                return StatusCode(500, "An error occurred while retrieving users");
            }
        }

        [HttpPut("user/role")]
        [Authorize(Roles = "Administrator")]
        public async Task<IActionResult> ChangeUserRole([FromBody] ChangeRoleRequest request)
        {
            try
            {
                if (string.IsNullOrEmpty(request.Username) || string.IsNullOrEmpty(request.NewRole))
                {
                    return BadRequest("Username and new role are required");
                }

                var success = await _authService.ChangeUserRole(request.Username, request.NewRole);
                
                if (!success)
                {
                    return BadRequest("Role change failed. The user may not exist or the role is invalid.");
                }

                return Ok(new { message = "User role updated successfully" });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error changing role for user {Username}", request.Username);
                return StatusCode(500, "An error occurred while changing user role");
            }
        }

        [HttpPut("user/deactivate/{username}")]
        [Authorize(Roles = "Administrator")]
        public async Task<IActionResult> DeactivateUser(string username)
        {
            try
            {
                if (string.IsNullOrEmpty(username))
                {
                    return BadRequest("Username is required");
                }

                var success = await _authService.DeactivateUser(username);
                
                if (!success)
                {
                    return BadRequest("User deactivation failed. The user may not exist.");
                }

                return Ok(new { message = "User deactivated successfully" });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error deactivating user {Username}", username);
                return StatusCode(500, "An error occurred while deactivating user");
            }
        }

        [HttpPut("user/activate/{username}")]
        [Authorize(Roles = "Administrator")]
        public async Task<IActionResult> ActivateUser(string username)
        {
            try
            {
                if (string.IsNullOrEmpty(username))
                {
                    return BadRequest("Username is required");
                }

                var success = await _authService.ActivateUser(username);
                
                if (!success)
                {
                    return BadRequest("User activation failed. The user may not exist.");
                }

                return Ok(new { message = "User activated successfully" });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error activating user {Username}", username);
                return StatusCode(500, "An error occurred while activating user");
            }
        }

        [HttpGet("validate")]
        [Authorize]
        public IActionResult ValidateToken()
        {
            return Ok(new { 
                isValid = true,
                username = User.Identity.Name,
                role = User.FindFirst(System.Security.Claims.ClaimTypes.Role)?.Value
            });
        }
    }

    public class LoginRequest
    {
        [Required]
        public string Username { get; set; }
        
        [Required]
        public string Password { get; set; }
    }

    public class LoginResponse
    {
        public string Username { get; set; }
        public string Token { get; set; }
        public string Role { get; set; }
        public DateTime Expires { get; set; }
    }

    public class RegisterRequest
    {
        [Required]
        public string Username { get; set; }
        
        [Required]
        public string Password { get; set; }
        
        public string Email { get; set; }
        
        [Required]
        public string Role { get; set; }
    }

    public class ChangeRoleRequest
    {
        [Required]
        public string Username { get; set; }
        
        [Required]
        public string NewRole { get; set; }
    }
}