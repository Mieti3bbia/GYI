// Each unit case owns its context and test doubles, so MSTest can run methods independently.
[assembly: Parallelize(Scope = ExecutionScope.MethodLevel)]
