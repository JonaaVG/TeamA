namespace GentleHealersApi.Exceptions
{
    // The appointment does not exist in the database;

    public class AppointmentNotFoundException : Exception
    {
        public AppointmentNotFoundException() : base("De afspraak bestaat niet.") { }
    }

    // The user is not allowed to touch this appointment or agenda at all
    public class AppointmentForbiddenException : Exception
    {
        public AppointmentForbiddenException(string message = "U heeft hier geen toegang toe.") : base(message) { }
    }

    // A business rule blocks the action (e.g. within 48 hours); the message is shown to the user
    public class AppointmentRuleException : Exception
    {
        public AppointmentRuleException(string message) : base(message) { }
    }
}