namespace Hypapdf;

/// <summary>Base class of the errors Hypapdf reports about a document.</summary>
public class PdfException : Exception
{
    /// <summary>Creates an exception.</summary>
    public PdfException(string message)
        : base(message)
    {
    }

    /// <summary>Creates an exception with an inner exception.</summary>
    public PdfException(string message, Exception? innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>The input is not a PDF, or it is damaged beyond what the reader can repair.</summary>
public sealed class PdfFormatException : PdfException
{
    /// <summary>Creates an exception.</summary>
    public PdfFormatException(string message)
        : base(message)
    {
    }

    /// <summary>Creates an exception with an inner exception.</summary>
    public PdfFormatException(string message, Exception? innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>The document is encrypted and the password is wrong, or it uses an encryption the reader does not support.</summary>
public sealed class PdfEncryptedException : PdfException
{
    /// <summary>Creates an exception.</summary>
    public PdfEncryptedException(string message)
        : base(message)
    {
    }
}
