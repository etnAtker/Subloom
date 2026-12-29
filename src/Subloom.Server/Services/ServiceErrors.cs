namespace Subloom.Server;

internal sealed class EntityNotFoundException : Exception;
internal sealed class WriteConflictException : Exception;
internal sealed class AccessDeniedException : Exception;
internal sealed class InvalidInputException(string message = "") : Exception(message);
