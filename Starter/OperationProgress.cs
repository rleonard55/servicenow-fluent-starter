namespace ServiceNowFluent;

internal sealed record OperationProgress(int Step, int Total, string Message);
