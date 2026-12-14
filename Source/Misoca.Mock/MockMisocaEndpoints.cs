using System.Text;

namespace Misoca.Mock
{
    /// <summary>モックの Misoca の入口 (/api/v3/... と /oauth2/...) を結び付ける。</summary>
    public static class MockMisocaEndpoints
    {
        public static IEndpointRouteBuilder MapMockMisoca(this IEndpointRouteBuilder app, MockMisoca mock)
        {
            async Task Handle(HttpContext context)
            {
                var request = await ToMockRequestAsync(context);
                var response = await mock.HandleAsync(request);
                if (response.Abort)
                {
                    context.Abort();
                    return;
                }
                context.Response.StatusCode = response.Status;
                foreach (var header in response.Headers) context.Response.Headers[header.Key] = header.Value;
                if (response.BinaryBody != null)
                {
                    context.Response.ContentType = response.ContentType;
                    await context.Response.Body.WriteAsync(response.BinaryBody);
                }
                else if (!string.IsNullOrEmpty(response.Body))
                {
                    context.Response.ContentType = response.ContentType + "; charset=utf-8";
                    await context.Response.WriteAsync(response.Body, Encoding.UTF8);
                }
            }

            app.Map(MockMisoca.ApiPath + "/{**path}", Handle);
            app.Map("/oauth2/{**path}", Handle);
            return app;
        }

        static async Task<MockRequest> ToMockRequestAsync(HttpContext context)
        {
            var http = context.Request;
            string body;
            using (var reader = new StreamReader(http.Body, Encoding.UTF8))
            {
                body = await reader.ReadToEndAsync();
            }
            return new MockRequest
            {
                Method = http.Method,
                Path = http.Path.Value ?? string.Empty,
                QueryString = http.QueryString.Value ?? string.Empty,
                Body = body.Length == 0 ? null : body,
                ContentType = http.ContentType,
                Authorization = http.Headers.Authorization.Count == 0 ? null : http.Headers.Authorization.ToString(),
                Origin = http.Scheme + "://" + http.Host.Value,
            };
        }
    }
}
