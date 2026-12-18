# BELLATRIX API Logging (Java)

**BELLATRIX-Java has no BDD-logging plugin for API tests** (the C# module does; the Java `bellatrix.api` module does not). Do not write code that expects `Bellatrix BDD` log lines, and do not promise them in a summary. What you get:

- `givenRequest()` logs every request (`.log().all()`).
- The base class configures REST Assured to log the request and the response **when a validation fails** (`LogDetail.ALL`).
- For the response of a passing call add `.then().log().all()`, or `.then().log().ifValidationFails()` to be explicit.
- Test start/end and results are logged by the BELLATRIX `BaseTest` plugins (the same as for web tests), according to the logging settings of the project.

```java
givenRequest()
        .get("/albums/10")
        .then()
        .log().ifValidationFails()
        .statusCode(200);
```

## Your own messages

Use the logger the project already uses (for example SLF4J); BELLATRIX-Java provides no static logger for API tests.

## Hooks

There are no request or assertion event hooks in `bellatrix.api`. For a cross-cutting need (a correlation id, timing, an extra log line) use a REST Assured `Filter` on the specification, added in an overridden `beforeEach()` (call `super.beforeEach()` first):

```java
@Override
protected void beforeEach() throws Exception {
    super.beforeEach();
    requestSpecification.filter((request, response, context) -> {
        var result = context.next(request, response);
        System.out.println(request.getMethod() + " " + request.getURI() + " -> " + result.statusCode());
        return result;
    });
}
```

Keep filters for cross-cutting concerns only; no test logic in them.
