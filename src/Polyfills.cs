#if NETSTANDARD2_0
using System.Threading;
using System.Threading.Tasks;

// The shim below is declared in the same namespace as the BCL type it extends, so every
// file that already imports that namespace picks it up without an extra using. It is
// internal, so it never leaks into Com.H.GraphAPI's public surface or collides with a
// consumer's own polyfills, and the whole file compiles out on net8.0+ where the BCL
// provides the real implementation.

namespace System.Net.Http
{
    /// <summary>
    /// netstandard2.0 shims for <see cref="HttpContent"/> members that only exist on the
    /// modern target frameworks.
    /// </summary>
    internal static class HttpContentPolyfills
    {
        /// <summary>
        /// Stands in for <c>HttpContent.ReadAsStringAsync(CancellationToken)</c> (available
        /// in .NET 5+), letting the send path call one overload on every target.
        /// </summary>
        /// <remarks>
        /// netstandard2.0's buffering read cannot be interrupted once it starts, so this
        /// honours cancellation only up front. That is enough for its one use — reading a
        /// failed response's error body, which is already buffered and small.
        /// </remarks>
        public static Task<string> ReadAsStringAsync(
            this HttpContent content, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return content.ReadAsStringAsync();
        }
    }
}
#endif
