namespace ServiceNowFluent;

internal sealed record OperationProgress(int Step, int Total, string Message);

internal enum DependencyReadiness { Checking, Preparing, Ready, Missing, Failed, Cancelled }
