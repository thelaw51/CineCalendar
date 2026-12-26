namespace CineCalendar.Showtimes;

/// <summary>A call failed. The message is written for the person using the app and is safe to show.</summary>
public class ShowtimesException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The API doesn't accept the token, so no other call will work either.</summary>
public sealed class TokenRejectedException() : ShowtimesException("showtimes-api.com rejected the API token.");

/// <summary>Nothing was sent, or nothing more should be, because the weekly allowance doesn't cover it.</summary>
public sealed class QuotaExceededException() : ShowtimesException("This week's API requests are used up.");
