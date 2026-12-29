require_relative 'base'

module SketchupLink
  module Commands
    # Hides or shows a PanelContainer (or panel) group in SketchUp.
    # When 'visible' is omitted or nil, toggles the current visibility.
    class SetObjectVisibility < Base
      def execute(request)
        require_keys_with_optional(request, %w[command id session_token], %w[visible])
        authenticate(request)

        model = Sketchup.active_model
        object = SketchupLink.object_registry.find(request['id'])
        group = object&.entity(model)
        unless group
          raise ArgumentError, "Object #{request['id']} is not in the SketchUp model. Load the project first."
        end

        target = if request.key?('visible') && !request['visible'].nil?
          value = request['visible']
          raise ArgumentError, 'visible must be a boolean.' unless value == true || value == false

          value
        else
          !group.visible?
        end

        EditContext.exit_if_inside(model, group) unless target

        label = object.respond_to?(:name) ? object.name : object.id
        model.start_operation("#{target ? 'Show' : 'Hide'} #{label}", true)
        begin
          group.visible = target
          model.selection.remove(group) if !target && model.selection.include?(group)
          model.commit_operation
        rescue StandardError
          model.abort_operation
          raise
        end

        response('set_object_visibility', id: object.id, visible: group.visible?)
      end
    end
  end
end
