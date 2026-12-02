// Add this to a new file in your Core/Models/ErrorHandling folder
namespace SageTIMSIntegration.Core.Models.ErrorHandling
{
    public class DatabaseException : Exception
    {
        public DatabaseException(string message) : base(message)
        {
        }

        public DatabaseException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }
}