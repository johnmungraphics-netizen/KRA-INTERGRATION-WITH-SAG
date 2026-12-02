using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;

namespace SageTIMSIntegration.Infrastructure.Security
{
    public class AuthenticationService
    {
        private readonly string _connectionString;
        private readonly ILogger<AuthenticationService> _logger;
        private readonly IConfiguration _configuration;

        public AuthenticationService(
            string connectionString,
            ILogger<AuthenticationService> logger,
            IConfiguration configuration)
        {
            _connectionString = connectionString ?? throw new ArgumentNullException(nameof(connectionString));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        }

        public async Task<(bool Success, string Token, string Role, string Username)> AuthenticateUser(string username, string password)
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                await connection.OpenAsync();

                using var command = connection.CreateCommand();
                command.CommandText = @"
                    SELECT Id, Username, PasswordHash, Salt, Role 
                    FROM UserSettings 
                    WHERE Username = @Username AND IsActive = 1";
                command.Parameters.AddWithValue("@Username", username);

                using var reader = await command.ExecuteReaderAsync();
                if (await reader.ReadAsync())
                {
                    var storedHash = reader.GetString(2); // PasswordHash
                    var salt = reader.GetString(3); // Salt
                    var role = reader.GetString(4); // Role

                    var computedHash = ComputePasswordHash(password, salt);
                    if (storedHash == computedHash)
                    {
                        // Update last login time
                        await UpdateLastLogin(connection, username);

                        // Generate JWT token
                        var token = GenerateJwtToken(username, role);
                        return (true, token, role, username);
                    }
                }

                _logger.LogWarning("Failed login attempt for user: {Username}", username);
                return (false, null, null, null);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error authenticating user {Username}", username);
                return (false, null, null, null);
            }
        }

        public async Task<bool> CreateUser(string username, string password, string email, string role)
        {
            try
            {
                // Check if user already exists
                if (await UserExists(username))
                {
                    _logger.LogWarning("User creation failed - username already exists: {Username}", username);
                    return false;
                }

                // Validate role
                if (!IsValidRole(role))
                {
                    _logger.LogWarning("User creation failed - invalid role: {Role}", role);
                    return false;
                }

                using var connection = new SqliteConnection(_connectionString);
                await connection.OpenAsync();

                // Create a secure random salt and hash the password
                var salt = Guid.NewGuid().ToString("N");
                var passwordHash = ComputePasswordHash(password, salt);

                using var command = connection.CreateCommand();
                command.CommandText = @"
                    INSERT INTO UserSettings (
                        Username, PasswordHash, Salt, Role,
                        EmailAddress, IsActive, CreatedAt, UpdatedAt
                    )
                    VALUES (
                        @Username, @PasswordHash, @Salt, @Role,
                        @EmailAddress, @IsActive, @CreatedAt, @UpdatedAt
                    )";
                command.Parameters.AddWithValue("@Username", username);
                command.Parameters.AddWithValue("@PasswordHash", passwordHash);
                command.Parameters.AddWithValue("@Salt", salt);
                command.Parameters.AddWithValue("@Role", role);
                command.Parameters.AddWithValue("@EmailAddress", email);
                command.Parameters.AddWithValue("@IsActive", 1);
                command.Parameters.AddWithValue("@CreatedAt", DateTime.UtcNow.ToString("o"));
                command.Parameters.AddWithValue("@UpdatedAt", DateTime.UtcNow.ToString("o"));

                await command.ExecuteNonQueryAsync();
                _logger.LogInformation("User created successfully: {Username} with role {Role}", username, role);
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating user {Username}", username);
                return false;
            }
        }

        public async Task<List<UserInfo>> GetAllUsers()
        {
            var users = new List<UserInfo>();
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                await connection.OpenAsync();

                using var command = connection.CreateCommand();
                command.CommandText = @"
                    SELECT Id, Username, EmailAddress, Role, IsActive, LastLogin, CreatedAt
                    FROM UserSettings
                    ORDER BY Username";

                using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    users.Add(new UserInfo
                    {
                        Id = reader.GetInt32(0),
                        Username = reader.GetString(1),
                        Email = !reader.IsDBNull(2) ? reader.GetString(2) : null,
                        Role = reader.GetString(3),
                        IsActive = reader.GetBoolean(4),
                        LastLogin = !reader.IsDBNull(5) ? DateTime.Parse(reader.GetString(5)) : null,
                        CreatedAt = DateTime.Parse(reader.GetString(6))
                    });
                }
                return users;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error retrieving users");
                return users;
            }
        }

        public async Task<bool> ChangeUserRole(string username, string newRole)
        {
            try
            {
                if (!IsValidRole(newRole))
                {
                    _logger.LogWarning("Role change failed - invalid role: {Role}", newRole);
                    return false;
                }

                using var connection = new SqliteConnection(_connectionString);
                await connection.OpenAsync();

                using var command = connection.CreateCommand();
                command.CommandText = @"
                    UPDATE UserSettings 
                    SET Role = @Role,
                        UpdatedAt = @UpdatedAt
                    WHERE Username = @Username";
                command.Parameters.AddWithValue("@Role", newRole);
                command.Parameters.AddWithValue("@UpdatedAt", DateTime.UtcNow.ToString("o"));
                command.Parameters.AddWithValue("@Username", username);

                var rowsAffected = await command.ExecuteNonQueryAsync();
                return rowsAffected > 0;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error changing role for user {Username}", username);
                return false;
            }
        }

        public async Task<bool> DeactivateUser(string username)
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                await connection.OpenAsync();

                using var command = connection.CreateCommand();
                command.CommandText = @"
                    UPDATE UserSettings 
                    SET IsActive = 0,
                        UpdatedAt = @UpdatedAt
                    WHERE Username = @Username";
                command.Parameters.AddWithValue("@UpdatedAt", DateTime.UtcNow.ToString("o"));
                command.Parameters.AddWithValue("@Username", username);

                var rowsAffected = await command.ExecuteNonQueryAsync();
                return rowsAffected > 0;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error deactivating user {Username}", username);
                return false;
            }
        }

        public async Task<bool> ActivateUser(string username)
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                await connection.OpenAsync();

                using var command = connection.CreateCommand();
                command.CommandText = @"
                    UPDATE UserSettings 
                    SET IsActive = 1,
                        UpdatedAt = @UpdatedAt
                    WHERE Username = @Username";
                command.Parameters.AddWithValue("@UpdatedAt", DateTime.UtcNow.ToString("o"));
                command.Parameters.AddWithValue("@Username", username);

                var rowsAffected = await command.ExecuteNonQueryAsync();
                return rowsAffected > 0;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error activating user {Username}", username);
                return false;
            }
        }

        private async Task UpdateLastLogin(SqliteConnection connection, string username)
        {
            try
            {
                using var command = connection.CreateCommand();
                command.CommandText = @"
                    UPDATE UserSettings 
                    SET LastLogin = @LastLogin,
                        UpdatedAt = @UpdatedAt
                    WHERE Username = @Username";
                command.Parameters.AddWithValue("@LastLogin", DateTime.UtcNow.ToString("o"));
                command.Parameters.AddWithValue("@UpdatedAt", DateTime.UtcNow.ToString("o"));
                command.Parameters.AddWithValue("@Username", username);

                await command.ExecuteNonQueryAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating last login for user {Username}", username);
            }
        }

        private async Task<bool> UserExists(string username)
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                await connection.OpenAsync();

                using var command = connection.CreateCommand();
                command.CommandText = "SELECT COUNT(*) FROM UserSettings WHERE Username = @Username";
                command.Parameters.AddWithValue("@Username", username);

                var count = (long)await command.ExecuteScalarAsync();
                return count > 0;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error checking if user exists {Username}", username);
                return false;
            }
        }

        private bool IsValidRole(string role)
        {
            // List of valid roles in the system
            var validRoles = new[] { "Administrator", "Operator", "Supervisor", "Viewer" };
            return Array.Exists(validRoles, r => r == role);
        }

        private string ComputePasswordHash(string password, string salt)
        {
            using var sha256 = SHA256.Create();
            // Combine password and salt
            var saltedPassword = password + salt;
            var passwordBytes = Encoding.UTF8.GetBytes(saltedPassword);
            // Compute hash
            var hashBytes = sha256.ComputeHash(passwordBytes);
            // Convert to string
            return Convert.ToBase64String(hashBytes);
        }

        private string GenerateJwtToken(string username, string role)
        {
            var securityKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(_configuration["JWT:Secret"] ?? 
                "ThisIsADefaultSecretKeyThatShouldBeChangedInProduction"));
            
            var credentials = new SigningCredentials(securityKey, SecurityAlgorithms.HmacSha256);
            
            var claims = new[]
            {
                new Claim(JwtRegisteredClaimNames.Sub, username),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
                new Claim(ClaimTypes.Name, username),
                new Claim(ClaimTypes.Role, role)
            };
            
            var token = new JwtSecurityToken(
                issuer: _configuration["JWT:Issuer"] ?? "SageTIMSIntegration",
                audience: _configuration["JWT:Audience"] ?? "SageTIMSIntegrationAPI",
                claims: claims,
                expires: DateTime.UtcNow.AddHours(1),
                signingCredentials: credentials
            );
            
            return new JwtSecurityTokenHandler().WriteToken(token);
        }
    }

    public class UserInfo
    {
        public int Id { get; set; }
        public string Username { get; set; }
        public string Email { get; set; }
        public string Role { get; set; }
        public bool IsActive { get; set; }
        public DateTime? LastLogin { get; set; }
        public DateTime CreatedAt { get; set; }
    }
}