Feature: Reviewed specification changes and assignment handoffs

  @US-TB01 @E1 @E2
  Scenario: Only the manager decision activates a technical proposal
    Given a case with an open technical clarification
    When the specialist proposes a new technical minimum
    Then the original requirement remains active
    When the manager accepts the proposal
    Then the request records the new technical revision

  @US-TB05 @E1 @E2
  Scenario: The new analyst can pick up a reassigned request
    Given a case with an open technical clarification
    When the manager reassigns the case with a next step and context note
    Then the new analyst can resume from the handoff
