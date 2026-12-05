namespace GentleHealersApi.Exceptions
{
    /// <summary>
    /// Thrown when a location update request contains invalid data.
    /// The controller translates this into a 400 Bad Request.
    /// </summary>
    public class LocationValidationException : Exception
    {
        public LocationValidationException(string message) : base(message) { }
    }
}