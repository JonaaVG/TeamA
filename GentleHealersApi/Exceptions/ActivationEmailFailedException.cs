namespace GentleHealersApi.Exceptions
{
    /// <summary>
    /// Thrown when the activation email could not be sent (AC 1.5.5).
    /// </summary>
    public class ActivationEmailFailedException : Exception
    {
        public ActivationEmailFailedException(Exception inner)
            : base("De activatiemail kon niet worden verstuurd.", inner)
        {
        }
    }
}