/*
	Dataphor
	This file is licensed under a modified BSD-license which can be found here: http://dataphor.org/dataphor_license.txt
*/

namespace Alphora.Dataphor.DAE.Schema
{
	using Alphora.Dataphor.DAE.Debug;
	using Alphora.Dataphor.DAE.Language;
	using Alphora.Dataphor.DAE.Language.D4;

	/// <summary>Everything about an operator that altering its body can change, as it was when the snapshot was taken.</summary>
	/// <remarks>
	/// A body, its text and what the compiler worked out from it belong together, so an alter that fails or is rolled back puts all
	/// of it back at once. Anything else an alter comes to change has to be added here.
	/// </remarks>
	internal sealed class OperatorSnapshot
	{
		public OperatorSnapshot(Operator operatorValue)
		{
			_operator = operatorValue;
			_metaData = operatorValue.MetaData == null ? null : operatorValue.MetaData.Copy();
			_locator = operatorValue.Locator;
			_declarationText = operatorValue.DeclarationText;
			_bodyText = operatorValue.BodyText;
			_block = operatorValue.Block.Copy();

			_modifiers = new Modifier[operatorValue.Operands.Count];
			for (int index = 0; index < _modifiers.Length; index++)
				_modifiers[index] = operatorValue.Operands[index].Modifier;

			_isLiteral = operatorValue.IsLiteral;
			_isFunctional = operatorValue.IsFunctional;
			_isDeterministic = operatorValue.IsDeterministic;
			_isRepeatable = operatorValue.IsRepeatable;
			_isNilable = operatorValue.IsNilable;
			_isRemotable = operatorValue.IsRemotable;
			_shouldRecompile = operatorValue.ShouldRecompile;
			operatorValue.Dependencies.CopyTo(_dependencies);

			AggregateOperator aggregateOperator = operatorValue as AggregateOperator;
			if (aggregateOperator != null)
			{
				_initializationText = aggregateOperator.InitializationText;
				_finalizationText = aggregateOperator.FinalizationText;
				_initialization = aggregateOperator.Initialization.Copy();
				_finalization = aggregateOperator.Finalization.Copy();
				_isOrderDependent = aggregateOperator.IsOrderDependent;
			}
		}

		private readonly Operator _operator;
		private readonly MetaData _metaData;
		private readonly DebugLocator _locator;
		private readonly string _declarationText;
		private readonly string _bodyText;
		private readonly OperatorBlock _block;
		private readonly Modifier[] _modifiers;
		private readonly bool _isLiteral;
		private readonly bool _isFunctional;
		private readonly bool _isDeterministic;
		private readonly bool _isRepeatable;
		private readonly bool _isNilable;
		private readonly bool _isRemotable;
		private readonly bool _shouldRecompile;
		private readonly ObjectList _dependencies = new ObjectList();

		// Of an aggregate operator only
		private readonly string _initializationText;
		private readonly string _finalizationText;
		private readonly OperatorBlock _initialization;
		private readonly OperatorBlock _finalization;
		private readonly bool _isOrderDependent;

		public void Restore()
		{
			_operator.MetaData = _metaData;
			_operator.Locator = _locator;
			_operator.DeclarationText = _declarationText;
			_operator.BodyText = _bodyText;
			_operator.Block.RestoreFrom(_block);

			for (int index = 0; index < _modifiers.Length; index++)
				_operator.Operands[index].Modifier = _modifiers[index];
			_operator.OperandsChanged();

			_operator.IsLiteral = _isLiteral;
			_operator.IsFunctional = _isFunctional;
			_operator.IsDeterministic = _isDeterministic;
			_operator.IsRepeatable = _isRepeatable;
			_operator.IsNilable = _isNilable;
			_operator.IsRemotable = _isRemotable;
			_operator.Dependencies.Clear();
			_operator.AddDependencies(_dependencies);

			// Not lowered: another session may have changed the owner's rights since the snapshot was taken.
			_operator.ShouldRecompile = _operator.ShouldRecompile || _shouldRecompile;

			AggregateOperator aggregateOperator = _operator as AggregateOperator;
			if (aggregateOperator != null)
			{
				aggregateOperator.InitializationText = _initializationText;
				aggregateOperator.FinalizationText = _finalizationText;
				aggregateOperator.Initialization.RestoreFrom(_initialization);
				aggregateOperator.Finalization.RestoreFrom(_finalization);
				aggregateOperator.IsOrderDependent = _isOrderDependent;
			}
		}
	}
}
